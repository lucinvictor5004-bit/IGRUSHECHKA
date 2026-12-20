#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using Unity.AI.Navigation;
using Unity.Netcode;
using Unity.Netcode.Components;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using ZaoLastCatch.Audio;
using ZaoLastCatch.Boat;
using ZaoLastCatch.Core;
using ZaoLastCatch.Creatures;
using ZaoLastCatch.Economy;
using ZaoLastCatch.Fishing;
using ZaoLastCatch.Networking;
using ZaoLastCatch.UI;

namespace ZaoLastCatch.Editor
{
    /// <summary>
    /// Step 3 Full Art-Pass Map Builder for «Гнилой Затон» («ЗАО ПОСЛЕДНИЙ УЛОВ», Unity 6 LTS).
    /// - Rebuilds all 4 Threat prefabs & Boss_Gendir01 prefab from real baked colored FBX (0 PrimitiveType.Capsule).
    /// - Enables GPU Instancing on environment & vegetation materials for 60+ FPS.
    /// - Generates a real 320x320m Unity Terrain bowl with 4 procedural stylized seamless 512x512 TerrainLayers.
    /// - Places Base_PierAndBooth, Prop_DockBridge chains, 4x Prop_FloodedGarage, Prop_RustyBarge,
    ///   65x Prop_SwampTreeAndReeds, 3 tall landmarks (Lighthouse, Power Tower, Giant Dead Tree + Cave),
    ///   all 3 POIs, all 6 friend Easter eggs, 5 FishingZoneVolumes, NavMeshSurface bake, WorldKillZone,
    ///   and pure-uGUI InGameMapAndCompassUI + Step2PlaygroundHudUI + auto-host bootstrapper.
    /// </summary>
    public static class Step3MapBuilder
    {
        private const string SoRoot = "Assets/_Project/ScriptableObjects";
        private const string PrefabRoot = "Assets/_Project/Prefabs";
        private const string MatRoot = "Assets/_Project/Art/Materials";
        private const string Step3MatRoot = "Assets/_Project/Art/Materials/Step3";
        private const string TerrainTexRoot = "Assets/_Project/Art/Textures/Terrain";
        private const string EnvArtRoot = "Assets/_Project/Art/Environment";
        private const string ScenePath = "Assets/_Project/Scenes/GniloyZaton_Main.unity";
        private const string TerrainDataPath = EnvArtRoot + "/Terrain_GniloyZaton.asset";
        private const string MatWaterPath = MatRoot + "/Mat_SwampWater.mat";
        private const string WaterMeshPath = PrefabRoot + "/Mesh_SwampWater400x400.asset";
        private const string NetPrefabsListPath = PrefabRoot + "/ZAO_NetworkPrefabsList.asset";
        private const string MapTexturePath = "Assets/_Project/Art/UI/Map_GniloyZaton.png";
        private const string Step3TestExePath = "B:/f/freeclodecode/project/ZAO_Posledniy_Ulov/Builds/Step3_Map_Test/Step3_Map_Test.exe";
        private const string ReleaseExePath = "B:/f/freeclodecode/project/ZAO_Posledniy_Ulov/Builds/ZAO_Posledniy_Ulov/ZAO_Posledniy_Ulov.exe";

        // Terrain geometry constants: 320 x 320m bowl, X: [-160, +160], Z: [-40, +280], Y: [-22, +18]
        private const float TerrainSizeX = 320f;
        private const float TerrainSizeZ = 320f;
        private const float TerrainHeight = 40f;
        private static readonly Vector3 TerrainOrigin = new Vector3(-160f, -22f, -40f);
        private const int HeightmapResolution = 257;
        private const int AlphamapResolution = 256;

        private struct BuildStats
        {
            public int ThreatPrefabsUpdated;
            public int InstancedMaterialsCount;
            public int BridgesPlaced;
            public int GaragesPlaced;
            public int TreesAndReedsPlaced;
            public int EasterEggsPlaced;
            public int LandmarksPlaced;
            public int FishingZonesPlaced;
        }

        [MenuItem("Tools/ZAO Last Catch/Step 3/Build Gniloy Zaton Full Map", priority = 300)]
        public static void BuildGniloyZatonFullMap()
        {
            try
            {
                Debug.Log("[Step3MapBuilder] === Starting Step 3 Full Art-Pass: «Гнилой Затон» ===");
                EnsureDirectories();

                BuildStats stats = new BuildStats();

                // Ensure core SOs & prefabs exist
                GameDatabaseSO database = AssetDatabase.LoadAssetAtPath<GameDatabaseSO>($"{SoRoot}/Database/GameDatabase.asset");
                SfxLibrarySO sfxLibrary = AssetDatabase.LoadAssetAtPath<SfxLibrarySO>($"{SoRoot}/Database/SfxLibrary.asset");
                if (database == null || sfxLibrary == null)
                {
                    ZaoProjectBuilder.GenerateAllDataAndPrefabs();
                    database = AssetDatabase.LoadAssetAtPath<GameDatabaseSO>($"{SoRoot}/Database/GameDatabase.asset");
                    sfxLibrary = AssetDatabase.LoadAssetAtPath<SfxLibrarySO>($"{SoRoot}/Database/SfxLibrary.asset");
                }

                // 1. Saved URP materials for Step 3 landmarks, props, terrain & Easter eggs
                EnsureStep3Materials();

                // 2. Upgrade Threat & Boss prefabs to real baked colored FBX (0 PrimitiveType.Capsule!)
                stats.ThreatPrefabsUpdated = RebuildAllThreatAndBossPrefabs(database);

                // 3. Enable GPU Instancing across all environment & foliage materials
                stats.InstancedMaterialsCount = EnableGpuInstancingOnEnvironmentMaterials();

                // 4. Generate 4 seamless 512x512 TerrainLayer textures & TerrainLayer assets
                TerrainLayer[] terrainLayers = EnsureTerrainLayers();

                // 5. Create fresh GniloyZaton_Main.unity scene
                Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

                // 6. Lighting, Fog & Fallback Overview Camera
                Light sunLight = ConfigureLightingAndAtmosphere();
                CreateFallbackOverviewCamera();

                // 7. Real 320x320m Unity Terrain Bowl with sculpted depths & 4-layer splat painting
                Terrain terrain = BuildGniloyZatonTerrain(terrainLayers);

                // 8. Swamp Water 400x400 + WaveHeightProvider at Y = 0
                WaveHeightProvider waveProvider = BuildSwampWater();

                // 9. ZAO Pier Base (Base_PierAndBooth.fbx) + invisible Scales & Shop triggers + Boat + Floodlight
                Transform pierTransform = BuildPierBase(
                    database,
                    out Bounds pierBounds,
                    out float pierDeckTopY,
                    out Transform playerSpawnPoint,
                    out Transform boatRespawnPoint);

                // 10. Wooden Bridges (Prop_DockBridge.fbx) to Reed Shallows (with 3 platforms) & Flooded Garages
                stats.BridgesPlaced = BuildDockBridgeNetworks(terrain, pierBounds, pierDeckTopY);

                // 11. Zone Structures: 4x Flooded Garages, Warehouse POI #2, Rusty Barge, Kazanka-404 POI #1, Deep Pit Buoys
                BuildZoneStructures(terrain, out int garagesPlaced);
                stats.GaragesPlaced = garagesPlaced;

                // 12. 3 Tall Landmarks (Lighthouse +22m, Power Tower +18m, Giant Twisted Tree +19m + Cave Grotto POI #3)
                stats.LandmarksPlaced = BuildThreeTallLandmarksAndCave(terrain);

                // 13. 65x Prop_SwampTreeAndReeds.fbx (GPU Instancing, varied scale/rotation)
                stats.TreesAndReedsPlaced = PlaceSwampTreesAndReeds(terrain, pierBounds);

                // 14. 6 Named Friend Easter Eggs (Igor, Sparta, Eldar, Nekit, UNTR, Naruto)
                stats.EasterEggsPlaced = BuildSixFriendEasterEggs(terrain, pierBounds, pierDeckTopY);

                // 15. 5 FishingZoneVolumes
                stats.FishingZonesPlaced = BuildFiveFishingZones(database);

                // 16. Bake NavMeshSurface across terrain, pier & bridges
                BakeSceneNavMesh(terrain);

                // 17. WorldKillZone + All Core/Network/Economy Managers + Auto-Start Bootstrapper
                BuildWorldKillZone(playerSpawnPoint, boatRespawnPoint);
                BuildSceneManagers(database, sfxLibrary, sunLight, waveProvider, playerSpawnPoint);

                // 18. Pure uGUI Canvas (Step2PlaygroundHudUI + InGameMapAndCompassUI + Shop + Settings)
                BuildSceneUiCanvas(database, pierTransform);

                // Save Scene & Build Settings
                EditorSceneManager.SaveScene(scene, ScenePath);
                RegisterSceneInBuildSettings(ScenePath);
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();

                Debug.Log(
                    $"[Step3MapBuilder] === Step 3 Build COMPLETE! ===\n" +
                    $"  Scene: {ScenePath}\n" +
                    $"  Terrain: {TerrainSizeX}x{TerrainSizeZ}m (HM {HeightmapResolution}x{HeightmapResolution}, 4 stylized TerrainLayers)\n" +
                    $"  Threat/Boss FBX Prefabs Updated: {stats.ThreatPrefabsUpdated}\n" +
                    $"  GPU Instanced Materials: {stats.InstancedMaterialsCount}\n" +
                    $"  Dock Bridges Placed: {stats.BridgesPlaced}\n" +
                    $"  Flooded Garages Placed: {stats.GaragesPlaced}\n" +
                    $"  Trees & Reeds Placed: {stats.TreesAndReedsPlaced}\n" +
                    $"  Tall Landmarks Placed: {stats.LandmarksPlaced}\n" +
                    $"  Friend Easter Eggs Placed: {stats.EasterEggsPlaced}\n" +
                    $"  Fishing Zones Placed: {stats.FishingZonesPlaced}");
            }
            catch (Exception ex)
            {
                Debug.LogError($"[Step3MapBuilder] BuildGniloyZatonFullMap FAILED: {ex}");
                if (Application.isBatchMode)
                {
                    EditorApplication.Exit(1);
                }
                throw;
            }
        }

        [MenuItem("Tools/ZAO Last Catch/Step 3/Build Step 3 Map Test EXE", priority = 301)]
        public static void BuildStep3MapTestExe()
        {
            try
            {
                BuildGniloyZatonFullMap();

                string outDir = Path.GetDirectoryName(Step3TestExePath);
                if (!string.IsNullOrEmpty(outDir) && !Directory.Exists(outDir))
                {
                    Directory.CreateDirectory(outDir);
                }

                BuildPlayerOptions options = new BuildPlayerOptions
                {
                    scenes = new[] { ScenePath },
                    locationPathName = Step3TestExePath,
                    target = BuildTarget.StandaloneWindows64,
                    options = BuildOptions.None
                };

                BuildReport report = BuildPipeline.BuildPlayer(options);
                BuildSummary summary = report.summary;

                if (summary.result == BuildResult.Succeeded)
                {
                    double mb = summary.totalSize / (1024.0 * 1024.0);
                    Debug.Log($"[Step3MapBuilder] STEP 3 TEST EXE SUCCEEDED: '{Step3TestExePath}' ({mb:F1} MB, {summary.totalTime.TotalSeconds:F1}s)");
                }
                else
                {
                    Debug.LogError($"[Step3MapBuilder] STEP 3 TEST EXE FAILED: {summary.result} (Errors: {summary.totalErrors}, Warnings: {summary.totalWarnings})");
                    if (Application.isBatchMode)
                    {
                        EditorApplication.Exit(1);
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogError($"[Step3MapBuilder] BuildStep3MapTestExe exception: {ex}");
                if (Application.isBatchMode)
                {
                    EditorApplication.Exit(1);
                }
            }
        }

        [MenuItem("Tools/ZAO Last Catch/Build Release Vertical Slice EXE (Steps 2-6)", priority = 302)]
        public static void BuildReleaseFullExe()
        {
            try
            {
                Debug.Log("[Step3MapBuilder] === Step 6 Content Generation + Full Map + Release EXE ===");
                Step6ContentGenerator.GenerateAllStep6Assets();
                BuildGniloyZatonFullMap();

                string outDir = Path.GetDirectoryName(ReleaseExePath);
                if (!string.IsNullOrEmpty(outDir) && !Directory.Exists(outDir))
                {
                    Directory.CreateDirectory(outDir);
                }

                BuildPlayerOptions options = new BuildPlayerOptions
                {
                    scenes = new[] { ScenePath },
                    locationPathName = ReleaseExePath,
                    target = BuildTarget.StandaloneWindows64,
                    options = BuildOptions.None
                };

                BuildReport report = BuildPipeline.BuildPlayer(options);
                BuildSummary summary = report.summary;

                if (summary.result == BuildResult.Succeeded)
                {
                    double mb = summary.totalSize / (1024.0 * 1024.0);
                    Debug.Log($"[Step3MapBuilder] RELEASE EXE SUCCEEDED: '{ReleaseExePath}' ({mb:F1} MB, {summary.totalTime.TotalSeconds:F1}s)");
                }
                else
                {
                    Debug.LogError($"[Step3MapBuilder] RELEASE EXE FAILED: {summary.result} (Errors: {summary.totalErrors}, Warnings: {summary.totalWarnings})");
                    if (Application.isBatchMode)
                    {
                        EditorApplication.Exit(1);
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogError($"[Step3MapBuilder] BuildReleaseFullExe exception: {ex}");
                if (Application.isBatchMode)
                {
                    EditorApplication.Exit(1);
                }
            }
        }

        #region 1. Threat & Boss FBX Prefabs (Zero PrimitiveType.Capsule)

        private static int RebuildAllThreatAndBossPrefabs(GameDatabaseSO database)
        {
            int count = 0;
            List<GameObject> updatedPrefabs = new List<GameObject>(5);

            updatedPrefabs.Add(BuildThreatPrefabFromFbx<FishInspectorPhantomAI>(
                "Threat_FishInspector",
                "Assets/_Project/Art/Threats/Threat_FishInspector.fbx",
                addNavMeshAgent: false,
                addSirenLight: true,
                useBoxCollider: true));
            count++;

            updatedPrefabs.Add(BuildThreatPrefabFromFbx<ReedWhispererAI>(
                "Threat_ReedWhisperer",
                "Assets/_Project/Art/Threats/Threat_ReedWhisperer.fbx",
                addNavMeshAgent: true,
                addSirenLight: false,
                useBoxCollider: false));
            count++;

            updatedPrefabs.Add(BuildThreatPrefabFromFbx<AccountantLeechAI>(
                "Threat_AccountantLeech",
                "Assets/_Project/Art/Threats/Threat_AccountantLeech.fbx",
                addNavMeshAgent: true,
                addSirenLight: false,
                useBoxCollider: false));
            count++;

            updatedPrefabs.Add(BuildThreatPrefabFromFbx<AbyssPullerAI>(
                "Threat_AbyssPuller",
                "Assets/_Project/Art/Threats/Threat_AbyssTentacle.fbx",
                addNavMeshAgent: false,
                addSirenLight: false,
                useBoxCollider: false));
            count++;

            GameObject bossPrefab = BuildThreatPrefabFromFbx<BossGendir01AI>(
                "Boss_Gendir01",
                "Assets/_Project/Art/Threats/Boss_Gendir01.fbx",
                addNavMeshAgent: false,
                addSirenLight: false,
                useBoxCollider: true);

            if (bossPrefab != null && database != null && database.fishes != null && database.fishes.Count > 0)
            {
                FishDataSO bossFish = database.fishes[database.fishes.Count - 1];
                for (int i = 0; i < database.fishes.Count; i++)
                {
                    if (database.fishes[i] != null && database.fishes[i].weightCategory == FishWeightCategory.GiantBoss)
                    {
                        bossFish = database.fishes[i];
                        break;
                    }
                }

                BossGendir01AI bossAi = bossPrefab.GetComponent<BossGendir01AI>();
                if (bossAi != null && bossFish != null)
                {
                    SetSerializedField(bossAi, "bossFishData", bossFish);
                    SetSerializedField(bossAi, "bossCarcassPrefab", bossFish.worldPrefab);
                    EditorUtility.SetDirty(bossPrefab);
                }
            }
            updatedPrefabs.Add(bossPrefab);
            count++;

            EnsurePrefabsInNetworkList(updatedPrefabs);
            Debug.Log($"[Step3MapBuilder] Rebuilt {count} Threat/Boss prefabs from baked colored FBX (0 capsules).");
            return count;
        }

        private static GameObject BuildThreatPrefabFromFbx<T>(
            string prefabName,
            string fbxPath,
            bool addNavMeshAgent,
            bool addSirenLight,
            bool useBoxCollider) where T : ThreatBaseAI
        {
            GameObject root = new GameObject(prefabName);
            root.AddComponent<NetworkObject>();
            root.AddComponent<NetworkTransform>();

            GameObject fbx = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            Bounds visualBounds = new Bounds(new Vector3(0f, 1.0f, 0f), new Vector3(1.2f, 2.0f, 1.2f));
            if (fbx != null)
            {
                GameObject model = (GameObject)PrefabUtility.InstantiatePrefab(fbx);
                model.name = "Model_FBX";
                model.transform.SetParent(root.transform, false);
                StripColliders(model);
                visualBounds = ComputeCombinedBounds(model);
            }
            else
            {
                Debug.LogWarning($"[Step3MapBuilder] Threat FBX missing at '{fbxPath}' for '{prefabName}'.");
            }

            if (useBoxCollider)
            {
                BoxCollider bc = root.AddComponent<BoxCollider>();
                bc.center = visualBounds.center - root.transform.position;
                bc.size = Vector3.Max(visualBounds.size, new Vector3(0.8f, 0.8f, 0.8f));
            }
            else
            {
                CapsuleCollider cc = root.AddComponent<CapsuleCollider>();
                cc.center = visualBounds.center - root.transform.position;
                cc.radius = Mathf.Max(0.35f, Mathf.Max(visualBounds.extents.x, visualBounds.extents.z));
                cc.height = Mathf.Max(cc.radius * 2f, visualBounds.size.y);
            }

            if (addNavMeshAgent)
            {
                NavMeshAgent agent = root.AddComponent<NavMeshAgent>();
                agent.radius = Mathf.Clamp(Mathf.Max(visualBounds.extents.x, visualBounds.extents.z), 0.35f, 0.85f);
                agent.height = Mathf.Clamp(visualBounds.size.y, 1.0f, 2.6f);
                agent.speed = 3.5f;
                agent.acceleration = 10f;
                agent.angularSpeed = 360f;
            }

            T ai = root.AddComponent<T>();

            if (addSirenLight)
            {
                GameObject sirenObj = new GameObject("SirenLight");
                sirenObj.transform.SetParent(root.transform, false);
                sirenObj.transform.localPosition = new Vector3(0f, visualBounds.max.y + 0.35f, 0f);
                Light light = sirenObj.AddComponent<Light>();
                light.type = LightType.Point;
                light.range = 18f;
                light.intensity = 4.5f;
                light.color = Color.red;
                SetSerializedField(ai, "sirenLight", light);
            }

            string path = $"{PrefabRoot}/{prefabName}.prefab";
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            UnityEngine.Object.DestroyImmediate(root);
            return prefab;
        }

        private static void EnsurePrefabsInNetworkList(List<GameObject> prefabs)
        {
            NetworkPrefabsList list = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(NetPrefabsListPath);
            if (list == null)
            {
                return;
            }

            for (int i = 0; i < prefabs.Count; i++)
            {
                GameObject p = prefabs[i];
                if (p == null) continue;

                bool exists = false;
                for (int j = 0; j < list.PrefabList.Count; j++)
                {
                    if (list.PrefabList[j].Prefab == p)
                    {
                        exists = true;
                        break;
                    }
                }

                if (!exists)
                {
                    list.Add(new NetworkPrefab { Prefab = p });
                }
            }

            EditorUtility.SetDirty(list);
        }

        #endregion

        #region 2. GPU Instancing & Saved Step 3 Materials

        private static int EnableGpuInstancingOnEnvironmentMaterials()
        {
            int count = 0;
            string[] guids = AssetDatabase.FindAssets("t:Material", new[] { MatRoot });
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (path.EndsWith("Mat_SwampWater.mat", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (mat != null && !mat.enableInstancing)
                {
                    mat.enableInstancing = true;
                    EditorUtility.SetDirty(mat);
                    count++;
                }
            }

            return count;
        }

        private static void EnsureStep3Materials()
        {
            // Stylized palette strictly from STYLEGUIDE.md
            CreateOrUpdateToonMaterial($"{Step3MatRoot}/Mat_Step3_LighthouseWall.mat", new Color(0.84f, 0.81f, 0.75f), 0.22f, 0f);
            CreateOrUpdateToonMaterial($"{Step3MatRoot}/Mat_Step3_LighthouseStripe.mat", new Color(1.0f, 0.42f, 0.10f), 0.28f, 0f);
            CreateOrUpdateToonMaterial($"{Step3MatRoot}/Mat_Step3_RustSteel.mat", new Color(0.55f, 0.27f, 0.17f), 0.35f, 0.65f);
            CreateOrUpdateToonMaterial($"{Step3MatRoot}/Mat_Step3_DarkMetal.mat", new Color(0.14f, 0.16f, 0.19f), 0.45f, 0.70f);
            CreateOrUpdateToonMaterial($"{Step3MatRoot}/Mat_Step3_DarkWood.mat", new Color(0.35f, 0.25f, 0.17f), 0.18f, 0f);
            CreateOrUpdateToonMaterial($"{Step3MatRoot}/Mat_Step3_WarmWood.mat", new Color(0.54f, 0.38f, 0.24f), 0.22f, 0f);
            CreateOrUpdateToonMaterial($"{Step3MatRoot}/Mat_Step3_CaveRock.mat", new Color(0.35f, 0.33f, 0.30f), 0.18f, 0f);
            CreateOrUpdateToonMaterial($"{Step3MatRoot}/Mat_Step3_Concrete.mat", new Color(0.49f, 0.45f, 0.40f), 0.20f, 0f);
            CreateOrUpdateToonMaterial($"{Step3MatRoot}/Mat_Step3_WarehouseRoof.mat", new Color(0.28f, 0.35f, 0.34f), 0.30f, 0.35f);
            CreateOrUpdateToonMaterial($"{Step3MatRoot}/Mat_Step3_BuoyOrange.mat", new Color(1.0f, 0.42f, 0.10f), 0.42f, 0.10f);
            CreateOrUpdateToonMaterial($"{Step3MatRoot}/Mat_Step3_WarningYellow.mat", new Color(0.95f, 0.79f, 0.14f), 0.38f, 0.05f);
            CreateOrUpdateToonMaterial($"{Step3MatRoot}/Mat_Step3_CouchFabric.mat", new Color(0.76f, 0.31f, 0.18f), 0.12f, 0f);
            CreateOrUpdateToonMaterial($"{Step3MatRoot}/Mat_Step3_CanvasKhaki.mat", new Color(0.43f, 0.45f, 0.34f), 0.15f, 0f);

            // Emissive lights
            CreateOrUpdateToonMaterial($"{Step3MatRoot}/Mat_Step3_WarmLamp.mat", new Color(1.0f, 0.78f, 0.38f), 0.6f, 0f, new Color(1.0f, 0.68f, 0.26f) * 3.2f);
            CreateOrUpdateToonMaterial($"{Step3MatRoot}/Mat_Step3_RedStrobe.mat", new Color(0.92f, 0.18f, 0.18f), 0.6f, 0f, new Color(1.0f, 0.14f, 0.10f) * 3.5f);

            // Volumetric-look transparent lighthouse beam cone
            CreateOrUpdateUnlitTransparentMaterial($"{Step3MatRoot}/Mat_Step3_BeaconBeam.mat", new Color(1.0f, 0.86f, 0.56f, 0.16f));

            // Checkered flag texture & material (Sparta Easter egg)
            Texture2D checkerTex = EnsureCheckeredFlagTexture();
            CreateOrUpdateToonMaterial($"{Step3MatRoot}/Mat_Step3_CheckeredFlag.mat", Color.white, 0.2f, 0f, null, checkerTex);

            // Igor's Depth Map stand material (uses Map_GniloyZaton.png!)
            Texture2D mapTex = AssetDatabase.LoadAssetAtPath<Texture2D>(MapTexturePath);
            CreateOrUpdateToonMaterial($"{Step3MatRoot}/Mat_Step3_IgorDepthMap.mat", Color.white, 0.25f, 0f, null, mapTex);

            // URP Terrain Lit material
            Shader terrainShader = Shader.Find("Universal Render Pipeline/Terrain/Lit");
            if (terrainShader != null)
            {
                string terrainMatPath = $"{Step3MatRoot}/Mat_Step3_Terrain.mat";
                Material tMat = AssetDatabase.LoadAssetAtPath<Material>(terrainMatPath);
                if (tMat == null)
                {
                    tMat = new Material(terrainShader);
                    AssetDatabase.CreateAsset(tMat, terrainMatPath);
                }
                else
                {
                    tMat.shader = terrainShader;
                }
                EditorUtility.SetDirty(tMat);
            }
        }

        private static Texture2D EnsureCheckeredFlagTexture()
        {
            string texPath = $"{TerrainTexRoot}/Tex_CheckeredFlag.png";
            if (!File.Exists(texPath))
            {
                const int size = 128;
                Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
                int cells = 8;
                int cellSize = size / cells;
                Color dark = new Color(0.14f, 0.15f, 0.18f, 1f);
                Color light = new Color(0.94f, 0.92f, 0.88f, 1f);
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        bool isLight = ((x / cellSize) + (y / cellSize)) % 2 == 0;
                        tex.SetPixel(x, y, isLight ? light : dark);
                    }
                }
                tex.Apply();
                File.WriteAllBytes(texPath, tex.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(tex);
                AssetDatabase.ImportAsset(texPath, ImportAssetOptions.ForceUpdate);
            }

            return AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
        }

        #endregion

        #region 3. Procedural Stylized 512x512 Seamless TerrainLayers & 320x320m Terrain

        private static TerrainLayer[] EnsureTerrainLayers()
        {
            var specs = new[]
            {
                ("Mud",       new Color(0.27f, 0.25f, 0.21f), new Color(0.19f, 0.17f, 0.14f), 11, 14f, 0.35f),
                ("WetSand",   new Color(0.47f, 0.43f, 0.35f), new Color(0.37f, 0.33f, 0.26f), 23, 12f, 0.42f),
                ("SwampGrass",new Color(0.31f, 0.42f, 0.28f), new Color(0.45f, 0.51f, 0.30f), 37, 10f, 0.18f),
                ("CliffRock", new Color(0.37f, 0.35f, 0.33f), new Color(0.26f, 0.25f, 0.24f), 53, 16f, 0.22f)
            };

            TerrainLayer[] layers = new TerrainLayer[specs.Length];
            for (int i = 0; i < specs.Length; i++)
            {
                var s = specs[i];
                string pngPath = $"{TerrainTexRoot}/Tex_Terrain_{s.Item1}.png";
                Texture2D diffuseTex = EnsureSeamlessStylizedTerrainTexture(pngPath, s.Item2, s.Item3, s.Item4);

                string layerPath = $"{TerrainTexRoot}/TL_{s.Item1}.terrainlayer";
                TerrainLayer layer = AssetDatabase.LoadAssetAtPath<TerrainLayer>(layerPath);
                if (layer == null)
                {
                    layer = new TerrainLayer();
                    AssetDatabase.CreateAsset(layer, layerPath);
                }

                layer.diffuseTexture = diffuseTex;
                layer.tileSize = new Vector2(s.Item5, s.Item5);
                layer.smoothness = s.Item6;
                layer.metallic = 0f;
                EditorUtility.SetDirty(layer);
                layers[i] = layer;
            }

            return layers;
        }

        /// <summary>
        /// Generates a tileable 512x512 hand-painted stylized texture using periodic 4D-torus-mapped
        /// value/brush noise so there are zero seams and zero photographic noise.
        /// </summary>
        private static Texture2D EnsureSeamlessStylizedTerrainTexture(string assetPath, Color colorA, Color colorB, int seed)
        {
            if (!File.Exists(assetPath))
            {
                const int size = 512;
                Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
                Color32[] pixels = new Color32[size * size];

                float ox1 = seed * 13.37f;
                float oy1 = seed * 7.91f;

                for (int y = 0; y < size; y++)
                {
                    float v = (float)y / size;
                    float ay = v * Mathf.PI * 2f;
                    float cy = Mathf.Cos(ay);
                    float sy = Mathf.Sin(ay);

                    for (int x = 0; x < size; x++)
                    {
                        float u = (float)x / size;
                        float ax = u * Mathf.PI * 2f;
                        float cx = Mathf.Cos(ax);
                        float sx = Mathf.Sin(ax);

                        // Tileable broad brush strokes (low + mid frequency only -> painterly, 0% photo noise)
                        float n1 = Mathf.PerlinNoise(ox1 + cx * 2.1f + sy * 0.6f, oy1 + cy * 2.1f + sx * 0.6f);
                        float n2 = Mathf.PerlinNoise(ox1 + 19.3f + sx * 4.5f, oy1 + 11.7f + cy * 4.5f);
                        float n3 = Mathf.PerlinNoise(ox1 + 41.1f + (cx + sx) * 6.5f, oy1 + 29.4f + (cy - sy) * 6.5f);

                        float blend = Mathf.Clamp01(n1 * 0.55f + n2 * 0.30f + n3 * 0.15f);
                        // Soft painterly posterization for stylized brush feel
                        blend = Mathf.Lerp(blend, Mathf.Round(blend * 6f) / 6f, 0.28f);

                        Color c = Color.Lerp(colorA, colorB, blend);
                        // Subtle edge highlight / AO variation
                        float accent = (n3 - 0.5f) * 0.08f;
                        c.r = Mathf.Clamp01(c.r + accent);
                        c.g = Mathf.Clamp01(c.g + accent);
                        c.b = Mathf.Clamp01(c.b + accent);
                        c.a = 1f;

                        pixels[y * size + x] = c;
                    }
                }

                tex.SetPixels32(pixels);
                tex.Apply();
                File.WriteAllBytes(assetPath, tex.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(tex);

                AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
                TextureImporter importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
                if (importer != null)
                {
                    importer.wrapMode = TextureWrapMode.Repeat;
                    importer.mipmapEnabled = true;
                    importer.anisoLevel = 4;
                    importer.SaveAndReimport();
                }
            }

            return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        }

        private static Terrain BuildGniloyZatonTerrain(TerrainLayer[] layers)
        {
            TerrainData data = AssetDatabase.LoadAssetAtPath<TerrainData>(TerrainDataPath);
            if (data == null)
            {
                data = new TerrainData();
                AssetDatabase.CreateAsset(data, TerrainDataPath);
            }

            data.heightmapResolution = HeightmapResolution;
            data.alphamapResolution = AlphamapResolution;
            data.size = new Vector3(TerrainSizeX, TerrainHeight, TerrainSizeZ);
            data.terrainLayers = layers;

            // 1. Sculpt heightmap strictly following LEVEL_BLOCKOUT.md basin topology
            float[,] heights = new float[HeightmapResolution, HeightmapResolution];
            for (int iz = 0; iz < HeightmapResolution; iz++)
            {
                float nz = (float)iz / (HeightmapResolution - 1);
                float worldZ = TerrainOrigin.z + nz * TerrainSizeZ;

                for (int ix = 0; ix < HeightmapResolution; ix++)
                {
                    float nx = (float)ix / (HeightmapResolution - 1);
                    float worldX = TerrainOrigin.x + nx * TerrainSizeX;

                    float worldY = EvaluateBasinWorldHeight(worldX, worldZ);
                    float hNorm = Mathf.Clamp01((worldY - TerrainOrigin.y) / TerrainHeight);
                    heights[iz, ix] = hNorm;
                }
            }
            data.SetHeights(0, 0, heights);

            // 2. Automatic 4-layer splatmap painting by world height + slope angle
            float[,,] alpha = new float[AlphamapResolution, AlphamapResolution, 4];
            for (int iz = 0; iz < AlphamapResolution; iz++)
            {
                float nz = (float)iz / (AlphamapResolution - 1);
                float worldZ = TerrainOrigin.z + nz * TerrainSizeZ;

                for (int ix = 0; ix < AlphamapResolution; ix++)
                {
                    float nx = (float)ix / (AlphamapResolution - 1);
                    float worldX = TerrainOrigin.x + nx * TerrainSizeX;

                    float worldY = TerrainOrigin.y + data.GetInterpolatedHeight(nx, nz);
                    float steepness = data.GetSteepness(nx, nz);
                    float noise = (Mathf.PerlinNoise(worldX * 0.045f + 12f, worldZ * 0.045f + 7f) - 0.5f) * 1.2f;

                    float wMud = 0f;
                    float wSand = 0f;
                    float wGrass = 0f;
                    float wRock = 0f;

                    // Rock only on very steep cliffs (> 38 deg) or high outer ridges (> +11.0m)
                    wRock = Mathf.Clamp01((steepness - 36f) / 18f) + Mathf.Clamp01((worldY - 11.0f + noise) / 4.5f) * 0.75f;

                    if (worldY < -1.2f + noise * 0.4f)
                    {
                        wMud = 1.0f;
                    }
                    else if (worldY < 1.1f + noise * 0.35f)
                    {
                        float t = Mathf.InverseLerp(-1.2f, 1.1f, worldY);
                        wMud = (1f - t) * 0.65f;
                        wSand = 0.85f;
                        wGrass = Mathf.Clamp01((worldY - 0.4f) / 1.0f) * 0.5f;
                    }
                    else
                    {
                        wGrass = 1.0f - Mathf.Clamp01(wRock * 0.85f);
                        wSand = Mathf.Clamp01(1f - (worldY - 1.1f) / 1.4f) * 0.35f;
                    }

                    float sum = wMud + wSand + wGrass + wRock;
                    if (sum <= 0.0001f)
                    {
                        wMud = 1f;
                        sum = 1f;
                    }

                    alpha[iz, ix, 0] = wMud / sum;
                    alpha[iz, ix, 1] = wSand / sum;
                    alpha[iz, ix, 2] = wGrass / sum;
                    alpha[iz, ix, 3] = wRock / sum;
                }
            }
            data.SetAlphamaps(0, 0, alpha);
            EditorUtility.SetDirty(data);

            GameObject terrainObj = Terrain.CreateTerrainGameObject(data);
            terrainObj.name = "Terrain_GniloyZaton";
            terrainObj.transform.position = TerrainOrigin;
            terrainObj.isStatic = true;

            Terrain terrain = terrainObj.GetComponent<Terrain>();
            terrain.heightmapPixelError = 5f;
            terrain.drawInstanced = true;

            Material terrainMat = AssetDatabase.LoadAssetAtPath<Material>($"{Step3MatRoot}/Mat_Step3_Terrain.mat");
            if (terrainMat != null)
            {
                terrain.materialTemplate = terrainMat;
            }

            // Guarantee solid physics collision & NavMeshSurface baking even if TerrainPhysics module is absent
            if (terrainObj.GetComponent<Collider>() == null)
            {
                AttachFallbackTerrainCollisionMesh(terrainObj.transform, data);
            }

            return terrain;
        }

        private static void AttachFallbackTerrainCollisionMesh(Transform terrainParent, TerrainData data)
        {
            const int gridRes = 129; // 128x128 quads = 2.5m precision across 320x320m bowl
            int vertCount = gridRes * gridRes;
            Vector3[] verts = new Vector3[vertCount];
            int[] tris = new int[(gridRes - 1) * (gridRes - 1) * 6];

            for (int iz = 0; iz < gridRes; iz++)
            {
                float nz = (float)iz / (gridRes - 1);
                float localZ = nz * TerrainSizeZ;
                for (int ix = 0; ix < gridRes; ix++)
                {
                    float nx = (float)ix / (gridRes - 1);
                    float localX = nx * TerrainSizeX;
                    float localY = data.GetInterpolatedHeight(nx, nz);
                    verts[iz * gridRes + ix] = new Vector3(localX, localY, localZ);
                }
            }

            int t = 0;
            for (int iz = 0; iz < gridRes - 1; iz++)
            {
                for (int ix = 0; ix < gridRes - 1; ix++)
                {
                    int v00 = iz * gridRes + ix;
                    int v10 = v00 + 1;
                    int v01 = v00 + gridRes;
                    int v11 = v01 + 1;
                    tris[t++] = v00;
                    tris[t++] = v01;
                    tris[t++] = v10;
                    tris[t++] = v10;
                    tris[t++] = v01;
                    tris[t++] = v11;
                }
            }

            const string colMeshPath = EnvArtRoot + "/Mesh_TerrainCollider_GniloyZaton.asset";
            Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(colMeshPath);
            if (mesh == null)
            {
                mesh = new Mesh { name = "Mesh_TerrainCollider_GniloyZaton" };
                AssetDatabase.CreateAsset(mesh, colMeshPath);
            }
            else
            {
                mesh.Clear();
            }

            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.vertices = verts;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            EditorUtility.SetDirty(mesh);

            GameObject colObj = new GameObject("Terrain_CollisionMesh");
            colObj.transform.SetParent(terrainParent, false);
            colObj.isStatic = true;
            MeshCollider mc = colObj.AddComponent<MeshCollider>();
            mc.sharedMesh = mesh;
        }

        /// <summary>
        /// Analytic basin height function for «Гнилой Затон» (Y=0 is water level):
        /// - Perimeter cliffs: +9..15m closing the 320x320m bowl naturally.
        /// - Pier shore (0, -18): dry clay-grass shore (+1.4..+2.0m), sloping to -1.8m under pier deck (0, 0).
        /// - Reed Shallows (-82, +48): shallow -2m bay + dry reed island (+1.35m) at (-75, +45).
        /// - Flooded Garages (+82, +55): -5m channel + eastern clay bank (+1.6..+2.4m) at (+95, +56).
        /// - Accounting Barge (-72, +142): -9m basin + Lighthouse Island (+2.8m) at (-95, +155).
        /// - Swamp Cave / Drain-1998 (+74, +152): rocky headland (+6.5m) with cove entrance (-5.5m) at (+68, +148).
        /// - Deep Pit (+4, +155): deep boss abyss down to -20.0m!
        /// </summary>
        private static float EvaluateBasinWorldHeight(float x, float z)
        {
            // Base lake bed depth
            float y = -4.2f;

            // Gentle organic swamp floor undulations
            float nLarge = (Mathf.PerlinNoise(x * 0.014f + 50f, z * 0.014f + 50f) - 0.5f) * 2.0f;
            float nSmall = (Mathf.PerlinNoise(x * 0.055f + 13f, z * 0.055f + 27f) - 0.5f) * 0.55f;
            y += nLarge * 0.45f + nSmall * 0.35f;

            // 1. Natural steep rocky-clay perimeter rim (+9..15m) closing the bowl with 0 invisible walls
            float edgeDistX = 160f - Mathf.Abs(x);
            float edgeDistSouth = z - (-40f);
            float edgeDistNorth = 280f - z;
            float minEdgeDist = Mathf.Min(edgeDistX, Mathf.Min(edgeDistSouth, edgeDistNorth));
            if (minEdgeDist < 34f)
            {
                float t = 1f - Mathf.Clamp01(minEdgeDist / 34f);
                float smoothRim = t * t * (3f - 2f * t);
                float ridgeNoise = Mathf.PerlinNoise(x * 0.032f + 100f, z * 0.032f + 100f) * 5.2f;
                y = Mathf.Lerp(y, 10.5f + ridgeNoise, smoothRim);
            }

            // 2. ZAO Pier Shore (0, -18) sloping cleanly into water under pier (0, 0)
            float pierShore = Gaussian2D(x, z, 0f, -20f, 24f, 13f);
            y = Mathf.Lerp(y, 1.55f, pierShore);
            float pierWaterPocket = Gaussian2D(x, z, 0f, 8f, 18f, 14f);
            y = Mathf.Lerp(y, -2.0f, pierWaterPocket * 0.85f);

            // 3. Reed Shallows (-82, +48): shallow -2m bay + dry walkable Reed Island at (-75, +45)
            float reedBay = Gaussian2D(x, z, -82f, 48f, 42f, 36f);
            y = Mathf.Lerp(y, -2.0f, reedBay * 0.78f);
            float reedIsland = Gaussian2D(x, z, -86f, 48f, 13f, 11f);
            y = Mathf.Lerp(y, 1.45f, reedIsland);
            float reedShoal = Gaussian2D(x, z, -52f, 34f, 10f, 9f);
            y = Mathf.Lerp(y, 0.55f, reedShoal * 0.75f);

            // 4. Flooded Garages (+82, +55): -5m channel + Eastern Shore (+2.0m) at (+98, +56) for Warehouse & Eldar
            float garageChannel = Gaussian2D(x, z, 75f, 55f, 32f, 30f);
            y = Mathf.Lerp(y, -5.0f, garageChannel * 0.82f);
            float eastBank = Gaussian2D(x, z, 104f, 58f, 20f, 26f);
            y = Mathf.Lerp(y, 2.1f, eastBank);

            // 5. Accounting Barge (-72, +142): -9m deep channel + Lighthouse Island (+2.9m) at (-95, +155)
            float bargeBasin = Gaussian2D(x, z, -64f, 138f, 34f, 32f);
            y = Mathf.Lerp(y, -9.0f, bargeBasin * 0.88f);
            float lighthouseIsland = Gaussian2D(x, z, -96f, 156f, 16f, 15f);
            y = Mathf.Lerp(y, 2.9f, lighthouseIsland);

            // 6. Swamp Cave / Drain-1998 (+74, +152): rocky headland (+7.2m) at (+86, +160) with water cove (-5.5m) at (+62, +146)
            float caveHeadland = Gaussian2D(x, z, 88f, 164f, 22f, 20f);
            y = Mathf.Lerp(y, 7.2f, caveHeadland * 0.90f);
            float caveCove = Gaussian2D(x, z, 62f, 144f, 16f, 15f);
            y = Mathf.Lerp(y, -5.5f, caveCove * 0.88f);

            // 7. Deep Pit (+4, +155): Boss abyss down to -20.0m!
            float deepPit = Gaussian2D(x, z, 4f, 155f, 36f, 34f);
            y = Mathf.Lerp(y, -20.0f, deepPit);

            return Mathf.Clamp(y, -21.0f, 16.5f);
        }

        private static float Gaussian2D(float x, float z, float cx, float cz, float rx, float rz)
        {
            float dx = (x - cx) / rx;
            float dz = (z - cz) / rz;
            return Mathf.Exp(-(dx * dx + dz * dz));
        }

        #endregion

        #region 4. Lighting, Water & Pier Base

        private static Light ConfigureLightingAndAtmosphere()
        {
            GameObject sunObj = new GameObject("DirectionalLight_Sun");
            Light sun = sunObj.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 1.38f;
            sun.color = new Color(1.0f, 0.945f, 0.816f, 1f); // #FFF1D0
            sun.shadows = LightShadows.Soft;
            sunObj.transform.rotation = Quaternion.Euler(46f, 32f, 0f);

            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = new Color(0.784f, 0.839f, 0.835f, 1f); // #C8D6D5
            RenderSettings.fogDensity = 0.0042f;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.42f, 0.57f, 0.69f, 1f);     // #6B92B0
            RenderSettings.ambientEquatorColor = new Color(0.56f, 0.63f, 0.64f, 1f);
            RenderSettings.ambientGroundColor = new Color(0.29f, 0.36f, 0.45f, 1f);  // #4A5D73

            return sun;
        }

        private static void CreateFallbackOverviewCamera()
        {
            GameObject camObj = new GameObject("LobbyOverviewCamera");
            Camera cam = camObj.AddComponent<Camera>();
            cam.fieldOfView = 70f;
            cam.farClipPlane = 450f;
            camObj.tag = "MainCamera";
            camObj.AddComponent<AudioListener>();
            camObj.transform.position = new Vector3(-8f, 12f, -24f);
            camObj.transform.LookAt(new Vector3(0f, 2f, 25f));
        }

        private static WaveHeightProvider BuildSwampWater()
        {
            GameObject waterObj = new GameObject("SwampWater_400x400");
            // Center over Z: [-40, +280] -> center Z = +120 so 400x400 water covers the entire 320x320 bowl with 40m margin!
            waterObj.transform.position = new Vector3(0f, 0f, 120f);

            MeshFilter mf = waterObj.AddComponent<MeshFilter>();
            MeshRenderer mr = waterObj.AddComponent<MeshRenderer>();
            mf.sharedMesh = AssetDatabase.LoadAssetAtPath<Mesh>(WaterMeshPath);
            mr.sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(MatWaterPath);
            mr.shadowCastingMode = ShadowCastingMode.Off;

            WaveHeightProvider wp = waterObj.AddComponent<WaveHeightProvider>();
            wp.BaseWaterLevel = 0f;
            wp.StormIntensity = 0.20f;
            return wp;
        }

        private static Transform BuildPierBase(
            GameDatabaseSO database,
            out Bounds pierBounds,
            out float deckTopY,
            out Transform playerSpawnPoint,
            out Transform boatRespawnPoint)
        {
            GameObject pierRoot = new GameObject("Zone01_PierBase");
            GameObject pierFbx = AssetDatabase.LoadAssetAtPath<GameObject>($"{EnvArtRoot}/Base_PierAndBooth.fbx");

            if (pierFbx != null)
            {
                GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(pierFbx);
                inst.name = "Base_PierAndBooth";
                inst.transform.SetParent(pierRoot.transform, false);
                inst.transform.position = new Vector3(0f, 0.75f, 0f);

                MeshFilter[] filters = inst.GetComponentsInChildren<MeshFilter>(includeInactive: true);
                for (int i = 0; i < filters.Length; i++)
                {
                    if (filters[i].sharedMesh != null && filters[i].GetComponent<Collider>() == null)
                    {
                        MeshCollider mc = filters[i].gameObject.AddComponent<MeshCollider>();
                        mc.sharedMesh = filters[i].sharedMesh;
                    }
                    filters[i].gameObject.isStatic = true;
                }

                pierBounds = ComputeCombinedBounds(inst);
                deckTopY = EstimatePierDeckTopY(pierBounds);
            }
            else
            {
                GameObject fallback = CreateStyledBox(
                    pierRoot.transform, "PierFallbackDeck",
                    new Vector3(0f, 0.9f, 0f), new Vector3(14f, 0.4f, 14f),
                    Quaternion.identity, $"{Step3MatRoot}/Mat_Step3_WarmWood.mat", isStatic: true);
                pierBounds = ComputeCombinedBounds(fallback);
                deckTopY = pierBounds.max.y;
            }

            // Solid deck BoxCollider so player feet never slip between pier planks
            GameObject deckSafety = new GameObject("PierDeck_SolidCollider");
            deckSafety.transform.SetParent(pierRoot.transform, false);
            deckSafety.isStatic = true;
            BoxCollider deckCol = deckSafety.AddComponent<BoxCollider>();
            const float slabThickness = 0.35f;
            deckCol.center = new Vector3(pierBounds.center.x, deckTopY - slabThickness * 0.5f, pierBounds.center.z);
            deckCol.size = new Vector3(Mathf.Max(11f, pierBounds.size.x), slabThickness, Mathf.Max(11f, pierBounds.size.z));

            // Gentle wooden ramp connecting Pier back edge to the southern clay bank (so player can walk onto land smoothly)
            CreateStyledBox(
                pierRoot.transform, "PierShoreApproachRamp",
                new Vector3(pierBounds.center.x, deckTopY - 0.35f, pierBounds.min.z - 2.6f),
                new Vector3(4.8f, 0.35f, 6.2f),
                Quaternion.Euler(9f, 0f, 0f),
                $"{Step3MatRoot}/Mat_Step3_WarmWood.mat",
                isStatic: true);

            // ScalesDeliveryZone trigger on the LEFT orange scales platform (matches Base_PierAndBooth visual!)
            GameObject scalesObj = new GameObject("BunkerScalesDeliveryZone");
            scalesObj.transform.SetParent(pierRoot.transform, false);
            scalesObj.transform.position = new Vector3(pierBounds.center.x - 3.3f, deckTopY + 1.0f, pierBounds.center.z + 1.2f);
            scalesObj.AddComponent<NetworkObject>();
            BoxCollider scalesTrigger = scalesObj.AddComponent<BoxCollider>();
            scalesTrigger.isTrigger = true;
            scalesTrigger.size = new Vector3(4.2f, 2.6f, 4.2f);
            ScalesDeliveryZone scales = scalesObj.AddComponent<ScalesDeliveryZone>();
            SetSerializedField(scales, "gameDatabase", database);

            // ShopTerminalController trigger right at Booth-1 window on the RIGHT side of the pier!
            GameObject shopObj = new GameObject("ZAO_Snab_ShopTerminal");
            shopObj.transform.SetParent(pierRoot.transform, false);
            shopObj.transform.position = new Vector3(pierBounds.center.x + 3.1f, deckTopY + 1.15f, pierBounds.center.z + 0.8f);
            shopObj.AddComponent<NetworkObject>();
            BoxCollider shopTrigger = shopObj.AddComponent<BoxCollider>();
            shopTrigger.isTrigger = true;
            shopTrigger.size = new Vector3(2.8f, 2.4f, 2.8f);
            ShopTerminalController shop = shopObj.AddComponent<ShopTerminalController>();
            SetSerializedField(shop, "gameDatabase", database);

            GameObject dropPoint = new GameObject("ShopDeliveryDropPoint");
            dropPoint.transform.SetParent(pierRoot.transform, false);
            dropPoint.transform.position = new Vector3(pierBounds.center.x, deckTopY + 0.6f, pierBounds.center.z);
            SetSerializedField(shop, "deliveryDropPoint", dropPoint.transform);

            // Warm ZAO Base Floodlight (visible across the entire swamp in dusk/night fog!)
            GameObject floodlightRoot = new GameObject("ZAO_Base_FloodlightBeacon");
            floodlightRoot.transform.SetParent(pierRoot.transform, false);
            floodlightRoot.transform.position = new Vector3(pierBounds.center.x, deckTopY + 7.5f, pierBounds.min.z + 2.5f);

            CreateStyledCylinder(
                floodlightRoot.transform, "FloodlightMast",
                new Vector3(0f, -3.75f, 0f), new Vector3(0.22f, 3.8f, 0.22f),
                Quaternion.identity, $"{Step3MatRoot}/Mat_Step3_RustSteel.mat", isStatic: true);

            GameObject bulb = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            bulb.name = "FloodlightGlowBulb";
            UnityEngine.Object.DestroyImmediate(bulb.GetComponent<Collider>());
            bulb.transform.SetParent(floodlightRoot.transform, false);
            bulb.transform.localScale = Vector3.one * 0.72f;
            AssignMaterial(bulb, $"{Step3MatRoot}/Mat_Step3_WarmLamp.mat");

            Light warmBeacon = floodlightRoot.AddComponent<Light>();
            warmBeacon.type = LightType.Point;
            warmBeacon.color = new Color(1.0f, 0.682f, 0.259f, 1f); // #FFAE42
            warmBeacon.intensity = 18f;
            warmBeacon.range = 42f;

            GameObject spotChild = new GameObject("FloodlightSpot");
            spotChild.transform.SetParent(floodlightRoot.transform, false);
            spotChild.transform.localRotation = Quaternion.Euler(28f, 0f, 0f);
            Light spot = spotChild.AddComponent<Light>();
            spot.type = LightType.Spot;
            spot.color = new Color(1.0f, 0.75f, 0.36f, 1f);
            spot.intensity = 22f;
            spot.range = 55f;
            spot.spotAngle = 78f;

            // Player Spawn Point cleanly above pier deck
            GameObject spawnObj = new GameObject("PlayerSpawnPoint");
            spawnObj.transform.SetParent(pierRoot.transform, false);
            spawnObj.transform.position = new Vector3(pierBounds.center.x, deckTopY + 1.6f, pierBounds.min.z + Mathf.Min(3.2f, pierBounds.size.z * 0.35f));
            spawnObj.transform.rotation = Quaternion.identity;
            playerSpawnPoint = spawnObj.transform;

            // Boat Respawn Point & Moored Kazanka-M right at the pier gangway (Y = 0.25m)
            Vector3 boatPos = new Vector3(pierBounds.max.x + 2.8f, 0.25f, pierBounds.center.z + 2.0f);
            Quaternion boatRot = Quaternion.Euler(0f, 15f, 0f);

            GameObject boatSpawnObj = new GameObject("BoatRespawnPoint");
            boatSpawnObj.transform.SetParent(pierRoot.transform, false);
            boatSpawnObj.transform.SetPositionAndRotation(boatPos, boatRot);
            boatRespawnPoint = boatSpawnObj.transform;

            GameObject boatPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabRoot}/Boat_Kazanka.prefab");
            if (boatPrefab != null)
            {
                GameObject boatInst = (GameObject)PrefabUtility.InstantiatePrefab(boatPrefab);
                boatInst.name = "Boat_Kazanka_PierMoored";
                boatInst.transform.SetPositionAndRotation(boatPos, boatRot);
            }

            return pierRoot.transform;
        }

        private static float EstimatePierDeckTopY(Bounds overallBounds)
        {
            Physics.SyncTransforms();
            Vector2[] offsets =
            {
                new Vector2(0f, -1.5f),
                new Vector2(-2.0f, -1.5f),
                new Vector2(1.5f, -2.0f),
                new Vector2(0f, 0.5f)
            };

            float sumY = 0f;
            int hits = 0;
            for (int i = 0; i < offsets.Length; i++)
            {
                Vector3 origin = new Vector3(overallBounds.center.x + offsets[i].x, overallBounds.max.y + 4f, overallBounds.center.z + offsets[i].y);
                RaycastHit[] allHits = Physics.RaycastAll(origin, Vector3.down, 20f);
                for (int h = 0; h < allHits.Length; h++)
                {
                    float y = allHits[h].point.y;
                    if (y > 0.5f && y < 2.4f && Vector3.Dot(allHits[h].normal, Vector3.up) > 0.85f)
                    {
                        sumY += y;
                        hits++;
                    }
                }
            }

            return hits > 0 ? sumY / hits : Mathf.Clamp(overallBounds.min.y + 1.55f, 1.1f, 2.0f);
        }

        #endregion

        #region 5. Wooden Bridges, Zone Structures, Landmarks & Easter Eggs

        private static int BuildDockBridgeNetworks(Terrain terrain, Bounds pierBounds, float deckTopY)
        {
            GameObject bridgesRoot = new GameObject("DockBridge_Networks");
            GameObject bridgeFbx = AssetDatabase.LoadAssetAtPath<GameObject>($"{EnvArtRoot}/Prop_DockBridge.fbx");
            int placed = 0;

            float bridgeY = Mathf.Clamp(deckTopY + 0.12f, 1.30f, 1.75f);

            // West chain: starts overlapping Pier West Edge -> Reed Shallows (-75, +45) (ZERO gap at pier!)
            Vector3[] westPath =
            {
                new Vector3(pierBounds.min.x + 0.8f, bridgeY, pierBounds.center.z + 1.0f),
                new Vector3(-24f, bridgeY, 12f),
                new Vector3(-48f, bridgeY, 27f),
                new Vector3(-72f, bridgeY, 42f)
            };
            placed += PlaceBridgeChain(bridgesRoot.transform, bridgeFbx, "WestBridge", westPath, segmentLength: 3.35f);

            // 3 Wooden Fishing Platforms branching off Reed Shallows walkways
            Vector3[] reedPlatforms =
            {
                new Vector3(-36f, bridgeY, 24f),
                new Vector3(-60f, bridgeY, 39f),
                new Vector3(-74f, bridgeY, 52f)
            };
            for (int i = 0; i < reedPlatforms.Length; i++)
            {
                CreateStyledBox(
                    bridgesRoot.transform, $"ReedShallows_FishingPlatform_{i + 1}",
                    reedPlatforms[i] + new Vector3(0f, -0.15f, 0f),
                    new Vector3(4.6f, 0.3f, 4.6f),
                    Quaternion.Euler(0f, 15f * i, 0f),
                    $"{Step3MatRoot}/Mat_Step3_WarmWood.mat",
                    isStatic: true);
            }

            // East chain: starts overlapping Pier East Edge -> Flooded Garages (+75, +55) (ZERO gap at pier!)
            Vector3[] eastPath =
            {
                new Vector3(pierBounds.max.x - 0.8f, bridgeY, pierBounds.center.z - 2.0f),
                new Vector3(28f, bridgeY, 14f),
                new Vector3(54f, bridgeY, 34f),
                new Vector3(76f, bridgeY, 52f)
            };
            placed += PlaceBridgeChain(bridgesRoot.transform, bridgeFbx, "EastBridge", eastPath, segmentLength: 3.35f);

            // Small wooden landing jetty onto Eastern Bank near Abandoned Warehouse
            float bankY = SampleTerrainY(terrain, 92f, 56f);
            CreateStyledBox(
                bridgesRoot.transform, "GarageShoreLanding",
                new Vector3(84f, Mathf.Max(bridgeY, bankY * 0.6f), 54f),
                new Vector3(12f, 0.35f, 3.6f),
                Quaternion.Euler(0f, -8f, 0f),
                $"{Step3MatRoot}/Mat_Step3_WarmWood.mat",
                isStatic: true);

            return placed;
        }

        private static int PlaceBridgeChain(Transform parent, GameObject bridgeFbx, string prefix, Vector3[] waypoints, float segmentLength)
        {
            int placed = 0;
            for (int w = 0; w < waypoints.Length - 1; w++)
            {
                Vector3 a = waypoints[w];
                Vector3 b = waypoints[w + 1];
                Vector3 delta = b - a;
                float dist = new Vector2(delta.x, delta.z).magnitude;
                int steps = Mathf.Max(1, Mathf.CeilToInt(dist / segmentLength));
                Quaternion rot = Quaternion.LookRotation(new Vector3(delta.x, 0f, delta.z).normalized, Vector3.up);

                // ONE continuous seamless invisible walkable BoxCollider across the entire span (ZERO holes/gaps!)
                GameObject spanColObj = new GameObject($"{prefix}_ContinuousWalkway_{w}");
                spanColObj.transform.SetParent(parent, false);
                spanColObj.transform.SetPositionAndRotation((a + b) * 0.5f, rot);
                spanColObj.isStatic = true;
                BoxCollider spanCol = spanColObj.AddComponent<BoxCollider>();
                spanCol.center = new Vector3(0f, -0.14f, 0f);
                spanCol.size = new Vector3(2.85f, 0.36f, dist + 2.2f);

                // Wooden junction deck at every bend so corners are 100% solid & seamless visually + physically
                CreateStyledBox(
                    parent, $"{prefix}_BendDeck_{w}",
                    b + new Vector3(0f, -0.14f, 0f),
                    new Vector3(3.4f, 0.28f, 3.4f),
                    rot,
                    $"{Step3MatRoot}/Mat_Step3_WarmWood.mat",
                    isStatic: true);

                for (int s = 0; s < steps; s++)
                {
                    float t = (s + 0.5f) / steps;
                    Vector3 pos = Vector3.Lerp(a, b, t);

                    if (bridgeFbx != null)
                    {
                        GameObject pivot = new GameObject($"{prefix}_{w}_{s}");
                        pivot.transform.SetParent(parent, false);
                        pivot.transform.SetPositionAndRotation(pos, rot);

                        GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(bridgeFbx);
                        inst.name = "DockBridgeMesh";
                        inst.transform.SetParent(pivot.transform, false);
                        // Preserve native FBX root rotation (-90 X from Blender) so deck lies horizontal & pilings go down!
                        inst.transform.localPosition = Vector3.zero;

                        // Align deck top cleanly to pivot Y (bridgeY)
                        Bounds bBounds = ComputeCombinedBounds(inst);
                        if (bBounds.size.y > 0.01f)
                        {
                            float deltaY = pos.y - bBounds.max.y;
                            inst.transform.position += new Vector3(0f, deltaY, 0f);
                        }

                        AddStaticCollidersAndSolidWalkway(pivot, segmentLength + 0.35f, 2.3f);
                    }
                    else
                    {
                        CreateStyledBox(
                            parent, $"{prefix}_{w}_{s}",
                            pos, new Vector3(2.6f, 0.25f, segmentLength + 0.3f),
                            rot, $"{Step3MatRoot}/Mat_Step3_WarmWood.mat", isStatic: true);
                    }
                    placed++;
                }
            }
            return placed;
        }

        private static void AddStaticCollidersAndSolidWalkway(GameObject inst, float length, float width)
        {
            MeshFilter[] filters = inst.GetComponentsInChildren<MeshFilter>(includeInactive: true);
            for (int i = 0; i < filters.Length; i++)
            {
                if (filters[i].sharedMesh != null && filters[i].GetComponent<Collider>() == null)
                {
                    MeshCollider mc = filters[i].gameObject.AddComponent<MeshCollider>();
                    mc.sharedMesh = filters[i].sharedMesh;
                }
                filters[i].gameObject.isStatic = true;
            }

            // Seamless flat walkway slab so NavMesh & CharacterController glide over bridge planks cleanly
            BoxCollider walkCol = inst.AddComponent<BoxCollider>();
            walkCol.center = new Vector3(0f, 0.05f, 0f);
            walkCol.size = new Vector3(width, 0.24f, length);
            inst.isStatic = true;
        }

        private static void BuildZoneStructures(Terrain terrain, out int garagesPlaced)
        {
            GameObject root = new GameObject("ZoneStructures_GniloyZaton");
            garagesPlaced = 0;

            // 1. 4x Prop_FloodedGarage.fbx in Zone 3 (Flooded Garages)
            GameObject garageFbx = AssetDatabase.LoadAssetAtPath<GameObject>($"{EnvArtRoot}/Prop_FloodedGarage.fbx");
            var garageSpecs = new[]
            {
                (new Vector3(68f, -0.45f, 48f), new Vector3(2f, 18f, -4f), 1.15f),
                (new Vector3(79f, -0.65f, 61f), new Vector3(-3f, -24f, 3f), 1.20f),
                (new Vector3(63f, -0.80f, 66f), new Vector3(4f, 105f, -5f), 1.10f),
                (new Vector3(86f, -0.35f, 43f), new Vector3(-2f, -12f, 2f), 1.15f)
            };

            for (int i = 0; i < garageSpecs.Length; i++)
            {
                var g = garageSpecs[i];
                if (garageFbx != null)
                {
                    GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(garageFbx);
                    inst.name = $"Prop_FloodedGarage_{i + 1}";
                    inst.transform.SetParent(root.transform, false);
                    inst.transform.position = g.Item1;
                    inst.transform.rotation = Quaternion.Euler(g.Item2) * inst.transform.localRotation;
                    inst.transform.localScale = Vector3.one * g.Item3;
                    AddMeshCollidersStatic(inst);
                }
                garagesPlaced++;
            }

            // 2. POI #2: Abandoned ZAO Warehouse on Eastern Shore (+96, +58)
            float whY = SampleTerrainY(terrain, 96f, 58f);
            GameObject warehouse = new GameObject("POI_02_AbandonedZaoWarehouse");
            warehouse.transform.SetParent(root.transform, false);
            warehouse.transform.position = new Vector3(96f, whY, 58f);
            warehouse.transform.rotation = Quaternion.Euler(0f, -108f, 0f);
            CreateStyledBox(warehouse.transform, "WarehouseBody", new Vector3(0f, 2.2f, 0f), new Vector3(9.5f, 4.4f, 6.8f), Quaternion.identity, $"{Step3MatRoot}/Mat_Step3_Concrete.mat", true);
            CreateStyledBox(warehouse.transform, "WarehouseRoof", new Vector3(0f, 4.65f, 0f), new Vector3(10.4f, 0.55f, 7.6f), Quaternion.Euler(0f, 0f, -4f), $"{Step3MatRoot}/Mat_Step3_WarehouseRoof.mat", true);
            CreateStyledBox(warehouse.transform, "WarehouseSign", new Vector3(0f, 3.8f, 3.55f), new Vector3(4.8f, 0.85f, 0.16f), Quaternion.identity, $"{Step3MatRoot}/Mat_Step3_BuoyOrange.mat", true);
            CreateWarmLantern(warehouse.transform, "WarehouseLantern", new Vector3(2.8f, 3.1f, 3.65f), 16f, 5.5f);

            // 3. Zone 4: Prop_RustyBarge.fbx at Accounting Barge (-58, +135)
            GameObject bargeFbx = AssetDatabase.LoadAssetAtPath<GameObject>($"{EnvArtRoot}/Prop_RustyBarge.fbx");
            if (bargeFbx != null)
            {
                GameObject barge = (GameObject)PrefabUtility.InstantiatePrefab(bargeFbx);
                barge.name = "Prop_RustyBarge_Accounting";
                barge.transform.SetParent(root.transform, false);
                barge.transform.position = new Vector3(-58f, 0.25f, 135f);
                barge.transform.rotation = Quaternion.Euler(2f, 32f, -3f) * barge.transform.localRotation;
                barge.transform.localScale = Vector3.one * 1.15f;
                AddMeshCollidersStatic(barge);
                CreateWarmLantern(barge.transform, "BargeDeckLantern", new Vector3(0f, 3.6f, 2.5f), 22f, 7.5f);
            }

            // 4. POI #1: Sunken Boat «Казанка-404» (tilted Boat_Kazanka.fbx at Reed Shallows)
            GameObject kazankaFbx = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Art/Boat/Boat_Kazanka.fbx");
            if (kazankaFbx != null)
            {
                GameObject sunken = (GameObject)PrefabUtility.InstantiatePrefab(kazankaFbx);
                sunken.name = "POI_01_SunkenBoat_Kazanka404";
                sunken.transform.SetParent(root.transform, false);
                sunken.transform.position = new Vector3(-75f, -0.32f, 45f);
                sunken.transform.rotation = Quaternion.Euler(24f, 142f, -31f);
                AddMeshCollidersStatic(sunken);
            }

            // 5. Zone 6: Deep Pit (+4, +155) Ring of 8 ZAO Orange Buoys & Rusty Pilings
            GameObject pitRing = new GameObject("DeepPit_BuoyRing");
            pitRing.transform.SetParent(root.transform, false);
            pitRing.transform.position = new Vector3(4f, 0f, 155f);
            const int buoyCount = 8;
            const float pitRadius = 26f;
            for (int i = 0; i < buoyCount; i++)
            {
                float angle = (i / (float)buoyCount) * Mathf.PI * 2f;
                Vector3 localPos = new Vector3(Mathf.Cos(angle) * pitRadius, 0f, Mathf.Sin(angle) * pitRadius);

                GameObject buoy = new GameObject($"DeepPit_Buoy_{i + 1}");
                buoy.transform.SetParent(pitRing.transform, false);
                buoy.transform.localPosition = localPos;
                CreateStyledCylinder(buoy.transform, "BuoyFloat", new Vector3(0f, 0.25f, 0f), new Vector3(0.95f, 0.45f, 0.95f), Quaternion.identity, $"{Step3MatRoot}/Mat_Step3_BuoyOrange.mat", true);
                CreateStyledCylinder(buoy.transform, "BuoyMast", new Vector3(0f, 1.35f, 0f), new Vector3(0.14f, 1.1f, 0.14f), Quaternion.identity, $"{Step3MatRoot}/Mat_Step3_RustSteel.mat", true);
                if (i % 2 == 0)
                {
                    CreateWarmLantern(buoy.transform, "BuoyGlow", new Vector3(0f, 2.35f, 0f), 14f, 3.2f);
                }
            }
        }

        private static int BuildThreeTallLandmarksAndCave(Terrain terrain)
        {
            GameObject root = new GameObject("ThreeTallLandmarks_And_Cave");

            // LANDMARK #1: Tilted Swamp Lighthouse (+22m) on Lighthouse Island (-95, +155)
            float lhY = SampleTerrainY(terrain, -95f, 155f);
            GameObject lighthouse = new GameObject("Landmark_01_TiltedLighthouse_22m");
            lighthouse.transform.SetParent(root.transform, false);
            lighthouse.transform.position = new Vector3(-95f, lhY - 0.5f, 155f);
            lighthouse.transform.rotation = Quaternion.Euler(0f, 22f, -4.5f); // Signature swamp tilt!

            CreateStyledCylinder(lighthouse.transform, "BaseFoundation", new Vector3(0f, 1.2f, 0f), new Vector3(5.6f, 1.4f, 5.6f), Quaternion.identity, $"{Step3MatRoot}/Mat_Step3_Concrete.mat", true);
            CreateStyledCylinder(lighthouse.transform, "TowerLower", new Vector3(0f, 5.5f, 0f), new Vector3(4.2f, 3.6f, 4.2f), Quaternion.identity, $"{Step3MatRoot}/Mat_Step3_LighthouseWall.mat", true);
            CreateStyledCylinder(lighthouse.transform, "TowerStripe1", new Vector3(0f, 10.6f, 0f), new Vector3(3.7f, 2.0f, 3.7f), Quaternion.identity, $"{Step3MatRoot}/Mat_Step3_LighthouseStripe.mat", true);
            CreateStyledCylinder(lighthouse.transform, "TowerUpper", new Vector3(0f, 14.6f, 0f), new Vector3(3.2f, 2.4f, 3.2f), Quaternion.identity, $"{Step3MatRoot}/Mat_Step3_LighthouseWall.mat", true);
            CreateStyledCylinder(lighthouse.transform, "TowerStripe2", new Vector3(0f, 17.6f, 0f), new Vector3(3.0f, 1.0f, 3.0f), Quaternion.identity, $"{Step3MatRoot}/Mat_Step3_LighthouseStripe.mat", true);
            CreateStyledCylinder(lighthouse.transform, "GalleryDeck", new Vector3(0f, 18.7f, 0f), new Vector3(4.4f, 0.35f, 4.4f), Quaternion.identity, $"{Step3MatRoot}/Mat_Step3_RustSteel.mat", true);
            CreateStyledCylinder(lighthouse.transform, "LanternGlassCore", new Vector3(0f, 20.2f, 0f), new Vector3(2.2f, 1.25f, 2.2f), Quaternion.identity, $"{Step3MatRoot}/Mat_Step3_WarmLamp.mat", false);
            CreateStyledCylinder(lighthouse.transform, "RoofCap", new Vector3(0f, 21.8f, 0f), new Vector3(2.9f, 0.65f, 2.9f), Quaternion.identity, $"{Step3MatRoot}/Mat_Step3_RustSteel.mat", true);

            // Rotating Lighthouse Beam + SpotLight
            GameObject beamPivot = new GameObject("LighthouseBeamPivot");
            beamPivot.transform.SetParent(lighthouse.transform, false);
            beamPivot.transform.localPosition = new Vector3(0f, 20.2f, 0f);

            Light beaconSpot = beamPivot.AddComponent<Light>();
            beaconSpot.type = LightType.Spot;
            beaconSpot.color = new Color(1.0f, 0.85f, 0.50f, 1f);
            beaconSpot.intensity = 45f;
            beaconSpot.range = 140f;
            beaconSpot.spotAngle = 42f;

            // Visible translucent volumetric-look light beam
            GameObject beamCone = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            beamCone.name = "VolumetricBeamVisual";
            UnityEngine.Object.DestroyImmediate(beamCone.GetComponent<Collider>());
            beamCone.transform.SetParent(beamPivot.transform, false);
            beamCone.transform.localPosition = new Vector3(0f, -1.5f, 24f);
            beamCone.transform.localRotation = Quaternion.Euler(93f, 0f, 0f);
            beamCone.transform.localScale = new Vector3(5.5f, 24f, 5.5f);
            AssignMaterial(beamCone, $"{Step3MatRoot}/Mat_Step3_BeaconBeam.mat");

            RotatingBeaconLight lhBeacon = beamPivot.AddComponent<RotatingBeaconLight>();
            lhBeacon.ConfigureRotation(beamPivot.transform, 34f, Vector3.up);

            // LANDMARK #2: Rusty Power Line Tower / Вышка ЛЭП (+18m) with blinking red aviation lamp at (+92, +68)
            float lepY = SampleTerrainY(terrain, 92f, 68f);
            GameObject powerTower = new GameObject("Landmark_02_PowerLineTower_18m");
            powerTower.transform.SetParent(root.transform, false);
            powerTower.transform.position = new Vector3(92f, lepY - 0.4f, 68f);

            Vector3[] legOffsets =
            {
                new Vector3(-2.1f, 0f, -2.1f),
                new Vector3(2.1f, 0f, -2.1f),
                new Vector3(-2.1f, 0f, 2.1f),
                new Vector3(2.1f, 0f, 2.1f)
            };
            for (int i = 0; i < legOffsets.Length; i++)
            {
                Vector3 bottom = legOffsets[i];
                Vector3 top = new Vector3(bottom.x * 0.22f, 17.5f, bottom.z * 0.22f);
                CreateStrut(powerTower.transform, $"TowerLeg_{i + 1}", bottom, top, 0.28f, $"{Step3MatRoot}/Mat_Step3_RustSteel.mat");
            }
            // Cross-arms & braces
            CreateStyledBox(powerTower.transform, "CrossArm_Low", new Vector3(0f, 11.5f, 0f), new Vector3(7.6f, 0.35f, 0.45f), Quaternion.identity, $"{Step3MatRoot}/Mat_Step3_RustSteel.mat", true);
            CreateStyledBox(powerTower.transform, "CrossArm_High", new Vector3(0f, 15.2f, 0f), new Vector3(6.2f, 0.32f, 0.40f), Quaternion.identity, $"{Step3MatRoot}/Mat_Step3_RustSteel.mat", true);
            CreateStyledBox(powerTower.transform, "MidBrace_A", new Vector3(0f, 6.0f, 0f), new Vector3(3.4f, 0.25f, 3.4f), Quaternion.identity, $"{Step3MatRoot}/Mat_Step3_RustSteel.mat", true);

            // Blinking Red Aviation Warning Lamp at +18m
            GameObject redLampObj = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            redLampObj.name = "AviationRedStrobe";
            UnityEngine.Object.DestroyImmediate(redLampObj.GetComponent<Collider>());
            redLampObj.transform.SetParent(powerTower.transform, false);
            redLampObj.transform.localPosition = new Vector3(0f, 18.1f, 0f);
            redLampObj.transform.localScale = Vector3.one * 0.85f;
            AssignMaterial(redLampObj, $"{Step3MatRoot}/Mat_Step3_RedStrobe.mat");

            Light redLight = redLampObj.AddComponent<Light>();
            redLight.type = LightType.Point;
            redLight.color = new Color(1.0f, 0.14f, 0.10f, 1f);
            redLight.range = 36f;
            redLight.intensity = 10f;

            RotatingBeaconLight towerStrobe = redLampObj.AddComponent<RotatingBeaconLight>();
            SetSerializedField(towerStrobe, "enableRotation", false);
            towerStrobe.ConfigureBlink(redLight, redLampObj.GetComponent<Renderer>(), new Color(1.0f, 0.14f, 0.10f, 1f), 1.5f, 0.40f, 0.2f, 12f, useSmoothPulse: false);

            // LANDMARK #3: Giant Twisted Dead Tree (+19m) with hanging lanterns at (+82, +162) + Swamp Cave / Drain-1998 (POI #3) at (+68, +148)
            float treeY = SampleTerrainY(terrain, 82f, 162f);
            GameObject giantTree = new GameObject("Landmark_03_GiantTwistedTree_19m");
            giantTree.transform.SetParent(root.transform, false);
            giantTree.transform.position = new Vector3(82f, treeY - 0.6f, 162f);

            CreateStrut(giantTree.transform, "TrunkBase", Vector3.zero, new Vector3(1.2f, 7.5f, -0.8f), 1.65f, $"{Step3MatRoot}/Mat_Step3_DarkWood.mat");
            CreateStrut(giantTree.transform, "TrunkMid", new Vector3(1.2f, 7.2f, -0.8f), new Vector3(-0.8f, 14.5f, 0.9f), 1.15f, $"{Step3MatRoot}/Mat_Step3_DarkWood.mat");
            CreateStrut(giantTree.transform, "TrunkCrown", new Vector3(-0.8f, 14.2f, 0.9f), new Vector3(0.6f, 19.2f, -0.4f), 0.70f, $"{Step3MatRoot}/Mat_Step3_DarkWood.mat");

            Vector3[] branchTips =
            {
                new Vector3(-6.2f, 15.8f, -3.5f),
                new Vector3(5.8f, 16.5f, 2.8f),
                new Vector3(-3.5f, 18.2f, 5.2f),
                new Vector3(4.2f, 13.0f, -5.5f)
            };
            for (int i = 0; i < branchTips.Length; i++)
            {
                Vector3 origin = i < 2 ? new Vector3(-0.4f, 13.8f, 0.6f) : new Vector3(0.4f, 11.2f, -0.4f);
                CreateStrut(giantTree.transform, $"DeadBranch_{i + 1}", origin, branchTips[i], 0.45f, $"{Step3MatRoot}/Mat_Step3_DarkWood.mat");
                CreateWarmLantern(giantTree.transform, $"HangingLantern_{i + 1}", branchTips[i] + new Vector3(0f, -1.2f, 0f), 20f, 6.5f);
            }

            // POI #3: Swamp Cave / Drain-1998 Grotto at (+68, 0, +148)
            GameObject cave = new GameObject("POI_03_SwampCave_Drain1998");
            cave.transform.SetParent(root.transform, false);
            cave.transform.position = new Vector3(68f, 0f, 148f);
            cave.transform.rotation = Quaternion.Euler(0f, -132f, 0f);

            // Rocky arch + stone ledge + concrete Soviet drain-1998 pipe
            CreateStyledBox(cave.transform, "CaveRockWall_Left", new Vector3(-4.8f, 3.2f, 0f), new Vector3(3.4f, 7.8f, 11f), Quaternion.Euler(0f, 0f, 8f), $"{Step3MatRoot}/Mat_Step3_CaveRock.mat", true);
            CreateStyledBox(cave.transform, "CaveRockWall_Right", new Vector3(4.8f, 3.2f, 0f), new Vector3(3.4f, 7.8f, 11f), Quaternion.Euler(0f, 0f, -8f), $"{Step3MatRoot}/Mat_Step3_CaveRock.mat", true);
            CreateStyledBox(cave.transform, "CaveRockRoof", new Vector3(0f, 6.8f, 0.5f), new Vector3(13.5f, 2.8f, 12.5f), Quaternion.Euler(4f, 0f, 0f), $"{Step3MatRoot}/Mat_Step3_CaveRock.mat", true);
            CreateStyledBox(cave.transform, "CaveBackWall", new Vector3(0f, 3.2f, 6.0f), new Vector3(12f, 8.0f, 2.6f), Quaternion.identity, $"{Step3MatRoot}/Mat_Step3_CaveRock.mat", true);
            CreateStyledBox(cave.transform, "CaveStoneLedge", new Vector3(2.4f, 0.65f, 2.6f), new Vector3(3.8f, 1.3f, 5.2f), Quaternion.identity, $"{Step3MatRoot}/Mat_Step3_Concrete.mat", true);
            CreateStyledCylinder(cave.transform, "DrainPipe_1998", new Vector3(-1.4f, 2.2f, 4.4f), new Vector3(2.4f, 2.2f, 2.4f), Quaternion.Euler(90f, 0f, 0f), $"{Step3MatRoot}/Mat_Step3_RustSteel.mat", true);

            return 3;
        }

        private static int PlaceSwampTreesAndReeds(Terrain terrain, Bounds pierBounds)
        {
            GameObject foliageRoot = new GameObject("Vegetation_SwampTreesAndReeds_65");
            GameObject treeFbx = AssetDatabase.LoadAssetAtPath<GameObject>($"{EnvArtRoot}/Prop_SwampTreeAndReeds.fbx");
            if (treeFbx == null)
            {
                Debug.LogWarning("[Step3MapBuilder] Prop_SwampTreeAndReeds.fbx not found!");
                return 0;
            }

            System.Random rng = new System.Random(20260303);
            int placed = 0;
            int attempts = 0;
            const int targetCount = 65;

            // Deterministic curated clusters + scattered perimeter/island placements
            Vector2[] curatedZones =
            {
                new Vector2(-82f, 48f),   // Reed Shallows
                new Vector2(-65f, 30f),   // West shore
                new Vector2(-95f, 148f),  // Lighthouse island
                new Vector2(-118f, 92f),  // West bank
                new Vector2(96f, 42f),    // East bank south
                new Vector2(105f, 82f),   // East bank mid
                new Vector2(88f, 174f),   // Cave headland
                new Vector2(-28f, -24f),  // South-west bank behind pier
                new Vector2(32f, -22f),   // South-east bank behind pier
                new Vector2(-42f, 232f),  // North-west rim
                new Vector2(45f, 235f)    // North-east rim
            };

            while (placed < targetCount && attempts < 1400)
            {
                attempts++;
                float x, z;
                if (placed < 44)
                {
                    Vector2 c = curatedZones[placed % curatedZones.Length];
                    x = c.x + (float)(rng.NextDouble() * 44.0 - 22.0);
                    z = c.y + (float)(rng.NextDouble() * 44.0 - 22.0);
                }
                else
                {
                    x = (float)(rng.NextDouble() * 286.0 - 143.0);
                    z = (float)(rng.NextDouble() * 286.0 - 26.0);
                }

                // Keep clear of Pier, Deep Pit center, and main boat fairway
                if (x > pierBounds.min.x - 8f && x < pierBounds.max.x + 10f && z > pierBounds.min.z - 6f && z < pierBounds.max.z + 14f)
                    continue;
                if (Vector2.Distance(new Vector2(x, z), new Vector2(4f, 155f)) < 36f)
                    continue;

                float y = SampleTerrainY(terrain, x, z);
                // Trees & reeds thrive in shallows (-1.4m) up to +7.5m banks
                if (y < -1.4f || y > 7.8f)
                    continue;

                GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(treeFbx);
                inst.name = $"Prop_SwampTreeAndReeds_{placed + 1:D2}";
                inst.transform.SetParent(foliageRoot.transform, false);
                inst.transform.position = new Vector3(x, y - 0.15f, z);
                inst.transform.rotation = Quaternion.Euler(
                    (float)(rng.NextDouble() * 6.0 - 3.0),
                    (float)(rng.NextDouble() * 360.0),
                    (float)(rng.NextDouble() * 6.0 - 3.0)) * inst.transform.localRotation;
                float scale = (float)(0.78 + rng.NextDouble() * 0.68);
                inst.transform.localScale = Vector3.one * scale;
                inst.isStatic = true;

                placed++;
            }

            return placed;
        }

        private static int BuildSixFriendEasterEggs(Terrain terrain, Bounds pierBounds, float pierDeckTopY)
        {
            GameObject root = new GameObject("EasterEggs_SixFriends");

            // 1. IGOR: Depth-map stand «Физическая карта глубин» on ZAO Pier
            GameObject igorStand = new GameObject("EasterEgg_01_Igor_DepthMapStand");
            igorStand.transform.SetParent(root.transform, false);
            igorStand.transform.position = new Vector3(pierBounds.min.x + 1.8f, pierDeckTopY, pierBounds.min.z + 2.8f);
            igorStand.transform.rotation = Quaternion.Euler(0f, 35f, 0f);
            CreateStyledBox(igorStand.transform, "EaselLegL", new Vector3(-0.6f, 0.85f, 0f), new Vector3(0.10f, 1.7f, 0.10f), Quaternion.identity, $"{Step3MatRoot}/Mat_Step3_DarkWood.mat", true);
            CreateStyledBox(igorStand.transform, "EaselLegR", new Vector3(0.6f, 0.85f, 0f), new Vector3(0.10f, 1.7f, 0.10f), Quaternion.identity, $"{Step3MatRoot}/Mat_Step3_DarkWood.mat", true);
            CreateStyledBox(igorStand.transform, "MapBoardFrame", new Vector3(0f, 1.45f, 0f), new Vector3(1.55f, 1.25f, 0.10f), Quaternion.Euler(-8f, 0f, 0f), $"{Step3MatRoot}/Mat_Step3_WarmWood.mat", true);
            CreateStyledBox(igorStand.transform, "MapBoardFace", new Vector3(0f, 1.45f, 0.06f), new Vector3(1.38f, 1.12f, 0.03f), Quaternion.Euler(-8f, 0f, 0f), $"{Step3MatRoot}/Mat_Step3_IgorDepthMap.mat", true);

            // 2. SPARTA: Windsock & Checkered Racing Flag at Reed Shallows Island (-84, +46)
            float spartaY = SampleTerrainY(terrain, -84f, 46f);
            GameObject spartaFlag = new GameObject("EasterEgg_02_Sparta_CheckeredFlag");
            spartaFlag.transform.SetParent(root.transform, false);
            spartaFlag.transform.position = new Vector3(-84f, spartaY, 46f);
            CreateStyledCylinder(spartaFlag.transform, "FlagPole", new Vector3(0f, 2.6f, 0f), new Vector3(0.14f, 2.6f, 0.14f), Quaternion.identity, $"{Step3MatRoot}/Mat_Step3_RustSteel.mat", true);
            CreateStyledBox(spartaFlag.transform, "CheckeredBanner", new Vector3(0.95f, 4.55f, 0f), new Vector3(1.85f, 1.05f, 0.06f), Quaternion.Euler(0f, 12f, -4f), $"{Step3MatRoot}/Mat_Step3_CheckeredFlag.mat", true);

            // 3. ELDAR: Market Stall «ИП Эльдар: Племенные петухи оптом» + Prop_RoosterBox at Flooded Garages Shore (+93, +49)
            float eldarY = SampleTerrainY(terrain, 93f, 49f);
            GameObject eldarStall = new GameObject("EasterEgg_03_Eldar_RoosterStall");
            eldarStall.transform.SetParent(root.transform, false);
            eldarStall.transform.position = new Vector3(93f, eldarY, 49f);
            eldarStall.transform.rotation = Quaternion.Euler(0f, -85f, 0f);
            CreateStyledBox(eldarStall.transform, "StallCounter", new Vector3(0f, 0.55f, 0f), new Vector3(3.2f, 1.1f, 1.2f), Quaternion.identity, $"{Step3MatRoot}/Mat_Step3_WarmWood.mat", true);
            CreateStyledBox(eldarStall.transform, "StallAwning", new Vector3(0f, 2.55f, 0f), new Vector3(3.6f, 0.18f, 1.8f), Quaternion.Euler(12f, 0f, 0f), $"{Step3MatRoot}/Mat_Step3_BuoyOrange.mat", true);
            CreateStyledBox(eldarStall.transform, "StallPostL", new Vector3(-1.45f, 1.3f, 0.45f), new Vector3(0.14f, 2.5f, 0.14f), Quaternion.identity, $"{Step3MatRoot}/Mat_Step3_DarkWood.mat", true);
            CreateStyledBox(eldarStall.transform, "StallPostR", new Vector3(1.45f, 1.3f, 0.45f), new Vector3(0.14f, 2.5f, 0.14f), Quaternion.identity, $"{Step3MatRoot}/Mat_Step3_DarkWood.mat", true);
            GameObject roosterPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabRoot}/Prop_RoosterBox.prefab");
            if (roosterPrefab != null)
            {
                GameObject roosterInst = (GameObject)PrefabUtility.InstantiatePrefab(roosterPrefab);
                roosterInst.name = "Eldar_RoosterBox_Display";
                roosterInst.transform.SetParent(eldarStall.transform, false);
                roosterInst.transform.localPosition = new Vector3(0f, 1.48f, 0f);
            }

            // 4. NEKIT: «Диван аварийного чилла» near Accounting Barge / Lighthouse Island (-88, +148)
            float nekitY = SampleTerrainY(terrain, -88f, 148f);
            GameObject nekitCouch = new GameObject("EasterEgg_04_Nekit_EmergencyChillCouch");
            nekitCouch.transform.SetParent(root.transform, false);
            nekitCouch.transform.position = new Vector3(-88f, nekitY, 148f);
            nekitCouch.transform.rotation = Quaternion.Euler(0f, 125f, 0f);
            CreateStyledBox(nekitCouch.transform, "CouchSeat", new Vector3(0f, 0.42f, 0f), new Vector3(2.3f, 0.48f, 0.95f), Quaternion.identity, $"{Step3MatRoot}/Mat_Step3_CouchFabric.mat", true);
            CreateStyledBox(nekitCouch.transform, "CouchBack", new Vector3(0f, 0.92f, -0.36f), new Vector3(2.3f, 0.72f, 0.24f), Quaternion.Euler(-8f, 0f, 0f), $"{Step3MatRoot}/Mat_Step3_CouchFabric.mat", true);
            CreateStyledBox(nekitCouch.transform, "CouchArmL", new Vector3(-1.05f, 0.68f, 0f), new Vector3(0.24f, 0.56f, 0.96f), Quaternion.identity, $"{Step3MatRoot}/Mat_Step3_CouchFabric.mat", true);
            CreateStyledBox(nekitCouch.transform, "CouchArmR", new Vector3(1.05f, 0.68f, 0f), new Vector3(0.24f, 0.56f, 0.96f), Quaternion.identity, $"{Step3MatRoot}/Mat_Step3_CouchFabric.mat", true);

            // 5. UNTR: Warning Sign «Осторожно: зона слепого заброса!» near Accounting Barge (-84, +143)
            float untrY = SampleTerrainY(terrain, -84f, 143f);
            GameObject untrSign = new GameObject("EasterEgg_05_UNTR_BlindCastSign");
            untrSign.transform.SetParent(root.transform, false);
            untrSign.transform.position = new Vector3(-84f, untrY, 143f);
            untrSign.transform.rotation = Quaternion.Euler(0f, 130f, 0f);
            CreateStyledCylinder(untrSign.transform, "SignPost", new Vector3(0f, 1.25f, 0f), new Vector3(0.12f, 1.25f, 0.12f), Quaternion.identity, $"{Step3MatRoot}/Mat_Step3_RustSteel.mat", true);
            CreateStyledBox(untrSign.transform, "WarningPlate", new Vector3(0f, 2.25f, 0.08f), new Vector3(1.45f, 0.95f, 0.08f), Quaternion.Euler(0f, 0f, 3f), $"{Step3MatRoot}/Mat_Step3_WarningYellow.mat", true);

            // 6. NARUTO: Night-Fixer's Stash with Amber Lantern inside Swamp Cave / Drain-1998 (+68, +148)
            GameObject narutoStash = new GameObject("EasterEgg_06_Naruto_CaveStash");
            narutoStash.transform.SetParent(root.transform, false);
            narutoStash.transform.position = new Vector3(68.2f, 1.32f, 148.5f);
            narutoStash.transform.rotation = Quaternion.Euler(0f, -132f, 0f);
            CreateStyledBox(narutoStash.transform, "StashCrate", new Vector3(0f, 0.38f, 0f), new Vector3(1.1f, 0.76f, 0.8f), Quaternion.identity, $"{Step3MatRoot}/Mat_Step3_CanvasKhaki.mat", true);
            CreateStyledBox(narutoStash.transform, "NoteScroll", new Vector3(0.18f, 0.79f, 0.10f), new Vector3(0.32f, 0.04f, 0.24f), Quaternion.Euler(0f, 22f, 0f), $"{Step3MatRoot}/Mat_Step3_LighthouseWall.mat", true);
            CreateWarmLantern(narutoStash.transform, "NarutoAmberLantern", new Vector3(-0.32f, 0.98f, 0f), 15f, 6.0f);

            return 6;
        }

        #endregion

        #region 6. Fishing Zones, NavMesh, WorldKillZone, Managers & Pure uGUI

        private static int BuildFiveFishingZones(GameDatabaseSO database)
        {
            GameObject root = new GameObject("FishingZones_GniloyZaton");

            CreateFishingZone(root.transform, FishingZoneId.Pier, "Причал ЗАО", new Vector3(0f, 0f, 14f), new Vector3(44f, 14f, 36f), 2.5f, database);
            CreateFishingZone(root.transform, FishingZoneId.ReedShallows, "Камышовая Отмель", new Vector3(-78f, 0f, 46f), new Vector3(68f, 14f, 64f), 2.5f, database);
            CreateFishingZone(root.transform, FishingZoneId.FloodedGarages, "Затопленные Гаражи", new Vector3(76f, 0f, 55f), new Vector3(68f, 14f, 66f), 5.5f, database);
            CreateFishingZone(root.transform, FishingZoneId.AccountingBarge, "Баржа Бухгалтерии", new Vector3(-62f, 0f, 138f), new Vector3(68f, 16f, 68f), 9.5f, database);
            CreateFishingZone(root.transform, FishingZoneId.DeepPit, "Глубокая Яма (Омут Начальства)", new Vector3(4f, 0f, 155f), new Vector3(84f, 24f, 76f), 20.0f, database);

            return 5;
        }

        private static void CreateFishingZone(Transform parent, FishingZoneId id, string title, Vector3 pos, Vector3 size, float depth, GameDatabaseSO db)
        {
            GameObject go = new GameObject($"FishingZone_{id}");
            go.transform.SetParent(parent, false);
            go.transform.position = pos;

            BoxCollider col = go.AddComponent<BoxCollider>();
            col.isTrigger = true;
            col.size = size;

            FishingZoneVolume zone = go.AddComponent<FishingZoneVolume>();
            List<FishSpawnWeightEntry> entries = new List<FishSpawnWeightEntry>();
            if (db != null && db.fishes != null)
            {
                for (int i = 0; i < db.fishes.Count; i++)
                {
                    FishDataSO f = db.fishes[i];
                    if (f != null && f.InhabitsZone(id))
                    {
                        entries.Add(new FishSpawnWeightEntry
                        {
                            fish = f,
                            baseWeight = f.rarity == FishRarity.Common ? 40f : (f.rarity == FishRarity.Uncommon ? 22f : 10f),
                            duskWeightBonus = f.rarity >= FishRarity.Rare ? 12f : 0f,
                            nightWeightBonus = f.rarity >= FishRarity.Rare ? 25f : 0f
                        });
                    }
                }
            }

            zone.ConfigureZone(id, title, depth, entries);
        }

        private static void BakeSceneNavMesh(Terrain terrain)
        {
            GameObject navObj = new GameObject("NavMesh_GniloyZaton");
            NavMeshSurface surface = navObj.AddComponent<NavMeshSurface>();
            surface.collectObjects = CollectObjects.All;
            surface.useGeometry = NavMeshCollectGeometry.PhysicsColliders;
            surface.BuildNavMesh();
            Debug.Log("[Step3MapBuilder] NavMeshSurface baked cleanly across Terrain, Pier & Dock Bridges.");
        }

        private static void BuildWorldKillZone(Transform playerSpawn, Transform boatSpawn)
        {
            GameObject kzObj = new GameObject("WorldKillZone");
            WorldKillZone kz = kzObj.AddComponent<WorldKillZone>();
            kz.Configure(playerSpawn, boatSpawn, killMinY: -12f, boundMinX: -165f, boundMaxX: 165f, boundMinZ: -45f, boundMaxZ: 285f);
        }

        private static void BuildSceneManagers(
            GameDatabaseSO database,
            SfxLibrarySO sfxLibrary,
            Light sunLight,
            WaveHeightProvider waveProvider,
            Transform playerSpawnPoint)
        {
            GameObject managersRoot = new GameObject("--- ZAO MANAGERS ---");

            // NetworkManager MUST be root object in NGO 2.2
            GameObject netMgrObj = new GameObject("NetworkManager");
            NetworkManager netMgr = netMgrObj.AddComponent<NetworkManager>();
            UnityTransport transport = netMgrObj.AddComponent<UnityTransport>();
            netMgr.NetworkConfig = new NetworkConfig
            {
                NetworkTransport = transport,
                TickRate = 30
            };

            GameObject playerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabRoot}/Player_ZAO.prefab");
            if (playerPrefab != null)
            {
                netMgr.NetworkConfig.PlayerPrefab = playerPrefab;
            }

            NetworkPrefabsList prefabsList = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(NetPrefabsListPath);
            if (prefabsList != null)
            {
                netMgr.NetworkConfig.Prefabs.NetworkPrefabsLists ??= new List<NetworkPrefabsList>();
                netMgr.NetworkConfig.Prefabs.NetworkPrefabsLists.Add(prefabsList);
            }

            GameObject sessionObj = new GameObject("NetworkSessionManager");
            sessionObj.transform.SetParent(managersRoot.transform, false);
            sessionObj.AddComponent<NetworkSessionManager>();
            sessionObj.AddComponent<VivoxProximityVoiceManager>();

            GameObject rosterObj = new GameObject("PlayerNetworkRegistry");
            rosterObj.transform.SetParent(managersRoot.transform, false);
            rosterObj.AddComponent<NetworkObject>();
            rosterObj.AddComponent<PlayerNetworkRegistry>();

            GameObject shiftObj = new GameObject("ShiftCycleManager");
            shiftObj.transform.SetParent(managersRoot.transform, false);
            shiftObj.AddComponent<NetworkObject>();
            ShiftCycleManager shiftMgr = shiftObj.AddComponent<ShiftCycleManager>();

            GameObject zinaObj = new GameObject("DispatcherZinaidaController");
            zinaObj.transform.SetParent(managersRoot.transform, false);
            zinaObj.AddComponent<NetworkObject>();
            zinaObj.AddComponent<DispatcherZinaidaController>();

            GameObject coreObj = new GameObject("CoreSystems");
            coreObj.transform.SetParent(managersRoot.transform, false);
            DayNightAtmosphereController atmo = coreObj.AddComponent<DayNightAtmosphereController>();
            coreObj.AddComponent<GraphicsPresetManager>();
            AudioManager audioMgr = coreObj.AddComponent<AudioManager>();
            coreObj.AddComponent<SaveProgressManager>();
            coreObj.AddComponent<GameJuiceController>();

            // Keep bootstrapper inactive for auto-host so the game starts cleanly on the live 3D Main Menu!
            Step2TestSceneBootstrapper boot = coreObj.AddComponent<Step2TestSceneBootstrapper>();
            SetSerializedField(boot, "playerSpawnPoint", playerSpawnPoint);
            SetSerializedField(boot, "autoStartLocalHost", false);
            SetSerializedField(boot, "killZoneY", -12f);

            EconomyConfigSO economyCfg = AssetDatabase.LoadAssetAtPath<EconomyConfigSO>($"{SoRoot}/Configs/EconomyConfig.asset");
            if (economyCfg != null)
            {
                SetSerializedField(shiftMgr, "economyConfig", economyCfg);
            }

            SetSerializedField(atmo, "directionalLight", sunLight);
            SetSerializedField(atmo, "waveHeightProvider", waveProvider);
            SetSerializedField(shiftMgr, "gameDatabase", database);
            SetSerializedField(shiftMgr, "atmosphereController", atmo);
            SetSerializedField(audioMgr, "sfxLibrary", sfxLibrary);
        }

        private static void BuildSceneUiCanvas(GameDatabaseSO database, Transform pierTransform)
        {
            GameObject uiRoot = new GameObject("ZAO_UI_Systems");

            // 1. Pure Adaptive uGUI Gameplay HUD (0 OnGUI)
            uiRoot.AddComponent<GameHudUI>();

            // 2. Pure Adaptive uGUI Compass & Stylized [M] Map (0 OnGUI)
            InGameMapAndCompassUI mapUi = uiRoot.AddComponent<InGameMapAndCompassUI>();
            Texture2D mapTex = AssetDatabase.LoadAssetAtPath<Texture2D>(MapTexturePath);
            SetSerializedField(mapUi, "mapTexture", mapTex);
            SetSerializedField(mapUi, "pierBaseTransform", pierTransform);

            // 3. Pure Adaptive uGUI Settings (4 tabs, immediate apply & persistence)
            SettingsMenuUI settingsUi = uiRoot.AddComponent<SettingsMenuUI>();

            // 4. Pure Adaptive uGUI Shop & Encyclopedia (20 fish + 10 upgrades)
            ShopAndEncyclopediaUI shopEnc = uiRoot.AddComponent<ShopAndEncyclopediaUI>();
            SetSerializedField(shopEnc, "gameDatabase", database);

            // 5. Pure Adaptive uGUI Main Menu, Lobby, Pause, Loading & Shift Summary
            MainMenuAndLobbyUI mainMenu = uiRoot.AddComponent<MainMenuAndLobbyUI>();
            SetSerializedField(mainMenu, "settingsMenu", settingsUi);
            SetSerializedField(mainMenu, "showOnStart", true);

            // 6. Pure Adaptive uGUI F1 Debug Cheat Menu
            uiRoot.AddComponent<DebugCheatMenuUI>();
        }

        #endregion

        #region 7. Geometry, Material & Utility Helpers

        private static float SampleTerrainY(Terrain terrain, float worldX, float worldZ)
        {
            if (terrain == null) return 0f;
            return terrain.SampleHeight(new Vector3(worldX, 0f, worldZ)) + terrain.transform.position.y;
        }

        private static GameObject CreateStyledBox(
            Transform parent, string name, Vector3 pos, Vector3 scale, Quaternion rot, string matPath, bool isStatic)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot;
            go.transform.localScale = scale;
            go.isStatic = isStatic;
            AssignMaterial(go, matPath);
            return go;
        }

        private static GameObject CreateStyledCylinder(
            Transform parent, string name, Vector3 pos, Vector3 scale, Quaternion rot, string matPath, bool isStatic)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot;
            go.transform.localScale = scale;
            go.isStatic = isStatic;
            AssignMaterial(go, matPath);
            return go;
        }

        private static void CreateStrut(Transform parent, string name, Vector3 a, Vector3 b, float thickness, string matPath)
        {
            Vector3 diff = b - a;
            float len = diff.magnitude;
            if (len < 0.01f) return;

            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = (a + b) * 0.5f;
            go.transform.localRotation = Quaternion.FromToRotation(Vector3.up, diff.normalized);
            go.transform.localScale = new Vector3(thickness, len * 0.5f, thickness);
            go.isStatic = true;
            AssignMaterial(go, matPath);
        }

        private static void CreateWarmLantern(Transform parent, string name, Vector3 localPos, float range, float intensity)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = name;
            UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = Vector3.one * 0.38f;
            AssignMaterial(go, $"{Step3MatRoot}/Mat_Step3_WarmLamp.mat");

            Light l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = new Color(1.0f, 0.70f, 0.28f, 1f);
            l.range = range;
            l.intensity = intensity;
        }

        private static void AssignMaterial(GameObject go, string matPath)
        {
            Renderer r = go.GetComponent<Renderer>();
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (r != null && mat != null)
            {
                r.sharedMaterial = mat;
            }
        }

        private static void AddMeshCollidersStatic(GameObject root)
        {
            MeshFilter[] filters = root.GetComponentsInChildren<MeshFilter>(includeInactive: true);
            for (int i = 0; i < filters.Length; i++)
            {
                if (filters[i].sharedMesh != null && filters[i].GetComponent<Collider>() == null)
                {
                    MeshCollider mc = filters[i].gameObject.AddComponent<MeshCollider>();
                    mc.sharedMesh = filters[i].sharedMesh;
                }
                filters[i].gameObject.isStatic = true;
            }
            root.isStatic = true;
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
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(includeInactive: true);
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

        private static Material CreateOrUpdateToonMaterial(
            string assetPath,
            Color baseColor,
            float smoothness,
            float metallic,
            Color? emissionColor = null,
            Texture2D mainTex = null)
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
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", baseColor);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
            if (mainTex != null && mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", mainTex);

            if (emissionColor.HasValue && mat.HasProperty("_EmissionColor"))
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", emissionColor.Value);
            }

            mat.enableInstancing = true;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material CreateOrUpdateUnlitTransparentMaterial(string assetPath, Color color)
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

            if (mat.HasProperty("_Surface"))
            {
                mat.SetFloat("_Surface", 1f);
                mat.SetFloat("_Blend", 0f);
                mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                mat.SetInt("_ZWrite", 0);
                mat.renderQueue = (int)RenderQueue.Transparent;
                mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            }

            mat.enableInstancing = true;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void RegisterSceneInBuildSettings(string sceneAssetPath)
        {
            List<EditorBuildSettingsScene> scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            for (int i = 0; i < scenes.Count; i++)
            {
                if (scenes[i].path == sceneAssetPath)
                {
                    scenes[i].enabled = true;
                    EditorBuildSettings.scenes = scenes.ToArray();
                    return;
                }
            }

            scenes.Insert(0, new EditorBuildSettingsScene(sceneAssetPath, true));
            EditorBuildSettings.scenes = scenes.ToArray();
        }

        private static void EnsureDirectories()
        {
            string[] dirs =
            {
                Step3MatRoot,
                TerrainTexRoot,
                EnvArtRoot,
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

        private static void SetSerializedField(UnityEngine.Object target, string fieldName, object value)
        {
            if (target == null) return;
            SerializedObject so = new SerializedObject(target);
            SerializedProperty prop = so.FindProperty(fieldName);
            if (prop == null) return;

            switch (value)
            {
                case UnityEngine.Object obj:
                    prop.objectReferenceValue = obj;
                    break;
                case float f:
                    prop.floatValue = f;
                    break;
                case int i:
                    prop.intValue = i;
                    break;
                case bool b:
                    prop.boolValue = b;
                    break;
                case string s:
                    prop.stringValue = s;
                    break;
            }

            so.ApplyModifiedPropertiesWithoutUndo();
        }

        #endregion
    }
}
#endif
