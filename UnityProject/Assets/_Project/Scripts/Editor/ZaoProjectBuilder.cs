#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using Unity.Netcode;
using Unity.Netcode.Components;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using ZaoLastCatch.Audio;
using ZaoLastCatch.Boat;
using ZaoLastCatch.CarryPhysics;
using ZaoLastCatch.Core;
using ZaoLastCatch.Creatures;
using ZaoLastCatch.Economy;
using ZaoLastCatch.Fishing;
using ZaoLastCatch.Networking;
using ZaoLastCatch.Player;
using ZaoLastCatch.UI;

namespace ZaoLastCatch.Editor
{
    /// <summary>
    /// One-click & CLI batchmode project builder for «ЗАО ПОСЛЕДНИЙ УЛОВ» (Unity 6 LTS).
    /// Generates all ScriptableObjects (14 Fish, 12 Shop Items, 5 Shifts, GameDatabase, SfxLibrary),
    /// URP materials, networked prefabs, the playable GniloyZaton_Main.unity scene, and exports StandaloneWindows64 EXE.
    /// </summary>
    public static class ZaoProjectBuilder
    {
        private const string SoRoot = "Assets/_Project/ScriptableObjects";
        private const string PrefabRoot = "Assets/_Project/Prefabs";
        private const string ScenePath = "Assets/_Project/Scenes/GniloyZaton_Main.unity";
        private const string MatWaterPath = "Assets/_Project/Art/Materials/Mat_SwampWater.mat";
        private const string WaterMeshPath = "Assets/_Project/Prefabs/Mesh_SwampWater400x400.asset";
        private const string NetPrefabsListPath = "Assets/_Project/Prefabs/ZAO_NetworkPrefabsList.asset";
        private const string WindowsBuildExePath = "B:/f/freeclodecode/project/ZAO_Posledniy_Ulov/Builds/ZAO_Posledniy_Ulov/ZAO_Posledniy_Ulov.exe";

        [MenuItem("Tools/ZAO Last Catch/1. Generate All Data & Prefabs", priority = 10)]
        public static void GenerateAllDataAndPrefabs()
        {
            Debug.Log("[ZaoProjectBuilder] === Step 1: Generating ScriptableObjects, Materials & Prefabs ===");
            EnsureDirectories();

            SfxLibrarySO sfxLibrary = GenerateSfxLibrary();
            List<FishDataSO> fishes = GenerateAllFishData();
            List<ShopItemSO> shopItems = GenerateAllShopItems();
            List<ShiftConfigSO> shifts = GenerateAllShiftConfigs();
            GameDatabaseSO database = GenerateGameDatabase(fishes, shopItems, shifts);

            Material waterMat = GenerateWaterMaterial();
            EnsureWaterMeshAsset();

            GameObject bobberPrefab = GenerateBobberPrefab();
            GameObject playerPrefab = GeneratePlayerPrefab(database, bobberPrefab);
            GameObject boatPrefab = GenerateBoatPrefab();

            Dictionary<string, GameObject> catchPrefabs = GenerateCatchPrefabs();
            BindCatchPrefabsToFishData(fishes, catchPrefabs);

            List<GameObject> threatPrefabs = GenerateThreatAndBossPrefabs(fishes);

            List<GameObject> allNetPrefabs = new List<GameObject> { playerPrefab, bobberPrefab, boatPrefab };
            foreach (GameObject go in catchPrefabs.Values)
            {
                if (go != null && !allNetPrefabs.Contains(go)) allNetPrefabs.Add(go);
            }

            foreach (GameObject go in threatPrefabs)
            {
                if (go != null && !allNetPrefabs.Contains(go)) allNetPrefabs.Add(go);
            }

            GenerateNetworkPrefabsList(allNetPrefabs);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[ZaoProjectBuilder] Step 1 complete: {fishes.Count} Fish, {shopItems.Count} ShopItems, {shifts.Count} Shifts, SfxLibrary ({(sfxLibrary != null ? "OK" : "Missing")}), WaterMat ({(waterMat != null ? "OK" : "Missing")}), {allNetPrefabs.Count} NetworkPrefabs.");
        }

        [MenuItem("Tools/ZAO Last Catch/2. Build Gniloy Zaton Main Scene", priority = 20)]
        public static void BuildGniloyZatonMainScene()
        {
            Debug.Log("[ZaoProjectBuilder] === Step 2: Building GniloyZaton_Main.unity ===");
            EnsureDirectories();

            GameDatabaseSO database = AssetDatabase.LoadAssetAtPath<GameDatabaseSO>($"{SoRoot}/Database/GameDatabase.asset");
            SfxLibrarySO sfxLibrary = AssetDatabase.LoadAssetAtPath<SfxLibrarySO>($"{SoRoot}/Database/SfxLibrary.asset");
            if (database == null || sfxLibrary == null)
            {
                GenerateAllDataAndPrefabs();
                database = AssetDatabase.LoadAssetAtPath<GameDatabaseSO>($"{SoRoot}/Database/GameDatabase.asset");
                sfxLibrary = AssetDatabase.LoadAssetAtPath<SfxLibrarySO>($"{SoRoot}/Database/SfxLibrary.asset");
            }

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // 1. Lighting & Atmosphere
            GameObject sunObj = new GameObject("DirectionalLight_Sun");
            Light sunLight = sunObj.AddComponent<Light>();
            sunLight.type = LightType.Directional;
            sunLight.intensity = 1.35f;
            sunLight.color = new Color(1.0f, 0.945f, 0.816f, 1f);
            sunLight.shadows = LightShadows.Soft;
            sunObj.transform.rotation = Quaternion.Euler(48f, 35f, 0f);

            // Fallback lobby camera (disabled when local player spawns)
            GameObject lobbyCamObj = new GameObject("LobbyOverviewCamera");
            Camera lobbyCam = lobbyCamObj.AddComponent<Camera>();
            lobbyCamObj.tag = "MainCamera";
            lobbyCamObj.AddComponent<AudioListener>();
            lobbyCamObj.transform.position = new Vector3(0f, 9f, -18f);
            lobbyCamObj.transform.LookAt(new Vector3(0f, 1.5f, 6f));

            // 2. Swamp Water 400x400m (128x128 tessellated mesh) + WaveHeightProvider
            GameObject waterObj = new GameObject("SwampWater_400x400");
            MeshFilter waterMf = waterObj.AddComponent<MeshFilter>();
            MeshRenderer waterMr = waterObj.AddComponent<MeshRenderer>();
            waterMf.sharedMesh = EnsureWaterMeshAsset();
            waterMr.sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(MatWaterPath);
            waterMr.shadowCastingMode = ShadowCastingMode.Off;
            WaveHeightProvider waveProvider = waterObj.AddComponent<WaveHeightProvider>();
            waveProvider.BaseWaterLevel = 0f;
            waveProvider.StormIntensity = 0.2f;

            // Swamp Floor
            GameObject floorObj = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floorObj.name = "SwampBottomFloor";
            floorObj.transform.position = new Vector3(0f, -8f, 0f);
            floorObj.transform.localScale = new Vector3(45f, 1f, 45f);
            ApplyTintMaterial(floorObj, new Color(0.11f, 0.14f, 0.10f));

            // 3. Pier Base Island + Scales + Shop Terminal
            BuildPierBaseIsland(database);

            // 4. 5 Fishing Zones + Landmarks (Reed Shallows, Flooded Garages, Accounting Barge, Deep Pit)
            BuildFiveZonesAndLandmarks(database);

            // 5. Kazanka-M Boat moored by the Pier
            GameObject boatPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabRoot}/Boat_Kazanka.prefab");
            if (boatPrefab != null)
            {
                GameObject boatInst = (GameObject)PrefabUtility.InstantiatePrefab(boatPrefab);
                boatInst.transform.position = new Vector3(8.5f, 0.35f, 10f);
                boatInst.transform.rotation = Quaternion.Euler(0f, 15f, 0f);
            }

            // 6. Core, Networking, Economy, Atmosphere, Audio & Juice Managers
            BuildSceneManagers(database, sfxLibrary, sunLight, waveProvider);

            // 7. UI Canvas + All 4 UI Controllers
            BuildSceneUICanvas(database);

            // Save Scene & register in Build Settings
            EditorSceneManager.SaveScene(scene, ScenePath);
            RegisterSceneInBuildSettings(ScenePath);
            AssetDatabase.SaveAssets();
            Debug.Log($"[ZaoProjectBuilder] Step 2 complete: Scene saved to '{ScenePath}' and added to Build Settings.");
        }

        [MenuItem("Tools/ZAO Last Catch/3. Build Windows EXE", priority = 30)]
        public static void BuildWindowsExe()
        {
            Debug.Log("[ZaoProjectBuilder] === Step 3: Building StandaloneWindows64 EXE ===");
            if (!File.Exists(ScenePath))
            {
                BuildGniloyZatonMainScene();
            }

            RegisterSceneInBuildSettings(ScenePath);

            string outDir = Path.GetDirectoryName(WindowsBuildExePath);
            if (!string.IsNullOrEmpty(outDir) && !Directory.Exists(outDir))
            {
                Directory.CreateDirectory(outDir);
            }

            BuildPlayerOptions options = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = WindowsBuildExePath,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary summary = report.summary;

            if (summary.result == BuildResult.Succeeded)
            {
                double sizeMb = summary.totalSize / (1024.0 * 1024.0);
                Debug.Log($"[ZaoProjectBuilder] BUILD SUCCEEDED! Path: '{WindowsBuildExePath}' | Size: {sizeMb:F2} MB | Time: {summary.totalTime.TotalSeconds:F1}s");
            }
            else
            {
                Debug.LogError($"[ZaoProjectBuilder] BUILD FAILED! Result: {summary.result} | Errors: {summary.totalErrors} | Warnings: {summary.totalWarnings}");
            }
        }

        /// <summary>
        /// Static CLI entry point for Unity batchmode:
        /// Unity.exe -batchmode -quit -projectPath ... -executeMethod ZaoLastCatch.Editor.ZaoProjectBuilder.BuildAllAndExportWindows
        /// </summary>
        public static void BuildAllAndExportWindows()
        {
            try
            {
                GenerateAllDataAndPrefabs();
                BuildGniloyZatonMainScene();
                BuildWindowsExe();
            }
            catch (Exception ex)
            {
                Debug.LogError($"[ZaoProjectBuilder] BuildAllAndExportWindows exception: {ex}");
                if (Application.isBatchMode)
                {
                    EditorApplication.Exit(1);
                }
            }
        }

        #region 1. ScriptableObject Auto-Generation

        private static List<FishDataSO> GenerateAllFishData()
        {
            var specs = new[]
            {
                ("fish_01_crucian", "Карась-Офисник", "Грустно вздыхает при вылове. Носит галстук на резинке.", FishWeightCategory.Light, FishRarity.Common, 1.5f, 15, 12f, 25f, new[] { FishingZoneId.Pier, FishingZoneId.ReedShallows }, TimeOfDayFlags.All, FishUniqueEffect.None, false),
                ("fish_02_perch", "Окунь-Гопник", "Щёлкает плавником в руках и требует семечек.", FishWeightCategory.Light, FishRarity.Common, 3.5f, 25, 16f, 32f, new[] { FishingZoneId.ReedShallows, FishingZoneId.FloodedGarages }, TimeOfDayFlags.Day | TimeOfDayFlags.Dusk, FishUniqueEffect.None, false),
                ("fish_03_eel_wire", "Угорь-Провода", "Живой удлинитель на 220В. Бьёт током всю мокрую лодку!", FishWeightCategory.Medium, FishRarity.Uncommon, 12f, 65, 28f, 50f, new[] { FishingZoneId.ReedShallows, FishingZoneId.FloodedGarages }, TimeOfDayFlags.Dusk | TimeOfDayFlags.Night, FishUniqueEffect.ElectricShock, false),
                ("fish_04_pike_stapler", "Щука-Степлер", "Клацает челюстями и сшивает штаны напарников скрепкой №10.", FishWeightCategory.Medium, FishRarity.Uncommon, 16f, 75, 32f, 55f, new[] { FishingZoneId.ReedShallows, FishingZoneId.FloodedGarages }, TimeOfDayFlags.All, FishUniqueEffect.None, false),
                ("fish_05_jelly_xerox", "Медуза-Ксерокс", "Светится в тумане и копирует лицо ближайшего сотрудника на купол.", FishWeightCategory.Medium, FishRarity.Rare, 18f, 95, 26f, 48f, new[] { FishingZoneId.AccountingBarge }, TimeOfDayFlags.Dusk | TimeOfDayFlags.Night, FishUniqueEffect.None, false),
                ("fish_06_rooster_box", "Коробка «ПЕТУХИ НА ПЛЕМЯ»", "Легендарная пасхалка Эльдара. Кукарекает на всё болото и агрит монстров!", FishWeightCategory.Medium, FishRarity.Anomaly, 22f, 180, 22f, 40f, new[] { FishingZoneId.Pier, FishingZoneId.ReedShallows }, TimeOfDayFlags.All, FishUniqueEffect.RoosterEasterEgg, false),
                ("fish_07_carp_brick", "Карп-Кирпич", "Аномальная плотность: тонет камнем за 3 секунды и даёт двойной крен.", FishWeightCategory.Medium, FishRarity.Uncommon, 28f, 85, 34f, 60f, new[] { FishingZoneId.FloodedGarages }, TimeOfDayFlags.All, FishUniqueEffect.None, true),
                ("fish_08_squid_tax", "Кальмар-Налоговик", "Выпускает чернильный акт сверки и списывает НДС прямо в пути.", FishWeightCategory.HeavyTwoPerson, FishRarity.Rare, 55f, 160, 52f, 75f, new[] { FishingZoneId.AccountingBarge }, TimeOfDayFlags.Dusk | TimeOfDayFlags.Night, FishUniqueEffect.TaxDrain, false),
                ("fish_09_catfish_lawyer", "Сом в Пиджаке", "Старший юрист ЗАО. При вылете сбивает с мостков и требует подпись.", FishWeightCategory.HeavyTwoPerson, FishRarity.Rare, 68f, 195, 60f, 85f, new[] { FishingZoneId.AccountingBarge, FishingZoneId.DeepPit }, TimeOfDayFlags.Dusk | TimeOfDayFlags.Night, FishUniqueEffect.None, false),
                ("fish_10_radiator", "Чугунная Батарея «Секция-7»", "Списана из бытовки в 1994 году. Тонет мгновенно, звенит на весах.", FishWeightCategory.HeavyTwoPerson, FishRarity.Uncommon, 72f, 140, 48f, 70f, new[] { FishingZoneId.Pier, FishingZoneId.FloodedGarages }, TimeOfDayFlags.All, FishUniqueEffect.None, true),
                ("fish_11_safe_chest", "Сейф Бухгалтерии", "Хранит печати, талоны на карася и просроченный квартальный отчёт.", FishWeightCategory.HeavyTwoPerson, FishRarity.Rare, 95f, 240, 62f, 80f, new[] { FishingZoneId.FloodedGarages, FishingZoneId.AccountingBarge }, TimeOfDayFlags.All, FishUniqueEffect.TaxDrain, true),
                ("fish_12_fridge_fish", "Рыба-Холодильник «Бирюса»", "Гудит компрессором, хлопает дверцей и топит неподготовленную лодку.", FishWeightCategory.HeavyTwoPerson, FishRarity.Anomaly, 115f, 290, 74f, 95f, new[] { FishingZoneId.FloodedGarages, FishingZoneId.DeepPit }, TimeOfDayFlags.Dusk | TimeOfDayFlags.Night, FishUniqueEffect.AcidHull, true),
                ("fish_13_sturgeon_pipe", "Осётр-Трубопровод", "Четырёхметровый гигант из Глубокой Ямы. Вытягивается только Репкой!", FishWeightCategory.HeavyTwoPerson, FishRarity.Anomaly, 165f, 380, 88f, 110f, new[] { FishingZoneId.DeepPit }, TimeOfDayFlags.Night, FishUniqueEffect.AcidHull, false),
                ("fish_14_boss_gendir", "Мега-Сом «Гендир-01»", "Генеральный директор «Гнилого Затона» (320 кг). Сдайте на весы для ЛИКВИДАЦИИ ЮРЛИЦА!", FishWeightCategory.GiantBoss, FishRarity.Boss, 320f, 1500, 120f, 150f, new[] { FishingZoneId.DeepPit }, TimeOfDayFlags.All, FishUniqueEffect.TaxDrain, false)
            };

            List<FishDataSO> list = new List<FishDataSO>(specs.Length);
            for (int i = 0; i < specs.Length; i++)
            {
                var s = specs[i];
                string path = $"{SoRoot}/Fish/Fish_{i + 1:D2}_{s.Item1}.asset";
                FishDataSO asset = LoadOrCreateAsset<FishDataSO>(path);
                asset.netId = (ushort)(i + 1);
                asset.id = s.Item1;
                asset.displayName = s.Item2;
                asset.encyclopediaDescription = s.Item3;
                asset.weightCategory = s.Item4;
                asset.rarity = s.Item5;
                asset.massKg = s.Item6;
                asset.weightRangeKg = new Vector2(s.Item6 * 0.85f, s.Item6 * 1.15f);
                asset.basePriceRubles = s.Item7;
                asset.pullResistance = s.Item8;
                asset.fishStamina = s.Item9;
                asset.habitatZones = s.Item10;
                asset.activeTimeMask = s.Item11;
                asset.uniqueEffect = s.Item12;
                asset.sinksInWater = s.Item13;
                EditorUtility.SetDirty(asset);
                list.Add(asset);
            }

            return list;
        }

        private static List<ShopItemSO> GenerateAllShopItems()
        {
            var specs = new[]
            {
                ("rod_fiberglass", ShopItemCategory.Rod, "Удочка «Стеклопласт-84»", "Списана с баланса профсоюза. +35% прочности лески.", 90, 1, 1.35f, "rod_strength"),
                ("rod_titanium", ShopItemCategory.Rod, "Спиннинг «Титан-Профком»", "Выдержит даже Сома в Пиджаке. +75% прочности лески.", 220, 2, 1.75f, "rod_strength"),
                ("rod_boss_winch", ShopItemCategory.Rod, "Лебёдочный бланк «ЗАО-Ликвидатор»", "Спецзаказ против Гендира-01. +120% прочности.", 420, 4, 2.20f, "rod_strength"),
                ("bait_worms", ShopItemCategory.Bait, "Банка «Черви-Ударники»", "Ускоряют поклёвку на 35%.", 40, 1, 1.35f, "bait_speed"),
                ("bait_sausage", ShopItemCategory.Bait, "Приманка «Колбаса с буфета»", "Пахнет ностальгией и авансом. +65% скорости клёва.", 85, 2, 1.65f, "bait_speed"),
                ("bait_tax_form", ShopItemCategory.Bait, "Приманка «Декларация 3-НДФЛ»", "Магнит для Кальмара-Налоговика и Гендира.", 140, 3, 1.95f, "bait_speed"),
                ("boat_motor", ShopItemCategory.BoatUpgrade, "Мотор «Ветерок-8М»", "Забудьте про вёсла! Скорость до 8.5 м/с (но глохнет от коряг).", 160, 1, 1.0f, "boat_motor"),
                ("boat_gunwales", ShopItemCategory.BoatUpgrade, "Надувные борта «Непотопляйка»", "Грузоподъёмность 420 кг, угол переворота увеличен до 72°.", 240, 2, 420f, "boat_gunwales"),
                ("boat_spotlight", ShopItemCategory.BoatUpgrade, "Прожектор «Око Начальства»", "Пробивает ночной туман и отпугивает Тягуна-Омутника.", 130, 2, 1.0f, "boat_spotlight"),
                ("gear_defib", ShopItemCategory.Gear, "Дефибриллятор «Искра-ЗАО»", "Воскрешает павшего товарища прямо на месте (дешевле, чем продавать за 15 ₽).", 150, 1, 50f, "defib"),
                ("gear_thermos", ShopItemCategory.Gear, "Термос с кипяточком", "Восстанавливает +45 HP и снимает дрожь после Камышника.", 60, 1, 45f, "heal"),
                ("gear_radio", ShopItemCategory.Gear, "Рация «Гранит-2»", "Связь на все 320 м. Осторожно: ор в рацию слышен монстрам вокруг слушателя!", 75, 1, 1.0f, "radio")
            };

            List<ShopItemSO> list = new List<ShopItemSO>(specs.Length);
            for (int i = 0; i < specs.Length; i++)
            {
                var s = specs[i];
                string path = $"{SoRoot}/ShopItems/Item_{i + 1:D2}_{s.Item1}.asset";
                ShopItemSO asset = LoadOrCreateAsset<ShopItemSO>(path);
                asset.netId = (ushort)(i + 1);
                asset.id = s.Item1;
                asset.category = s.Item2;
                asset.displayName = s.Item3;
                asset.funnyDescription = s.Item4;
                asset.priceRubles = s.Item5;
                asset.requiredShift = s.Item6;
                asset.primaryBonusValue = s.Item7;
                asset.bonusTag = s.Item8;
                EditorUtility.SetDirty(asset);
                list.Add(asset);
            }

            return list;
        }

        private static List<ShiftConfigSO> GenerateAllShiftConfigs()
        {
            var specs = new[]
            {
                (1, "Смена 1: Испытательный срок", 200, 780f, false,
                    "Бригада, добро пожаловать в Гнилой Затон! Соберите 200 ₽ на весах, пока не закрылись створки.",
                    "План выполнен. В терминале ЗАО-Снаб открыт доступ к мотору «Ветерок-8М».",
                    "Провал в первый же день?! Списываю бригаду в болото!",
                    new[] { "Рыбнадзор-Фантом" }),
                (2, "Смена 2: Плановая проверка", 360, 780f, false,
                    "Квота повышена до 360 ₽. В камышах проснулся Шептун — не орите в микрофон без дела!",
                    "Отлично! Бухгалтерия одобрила премию. Проверьте лодку перед выходом.",
                    "Недостача по кассе! Оформляю акт о списании личного состава!",
                    new[] { "Рыбнадзор-Фантом", "Камышник-Шептун" }),
                (3, "Смена 3: Налоговый период", 540, 780f, false,
                    "Смена 3! У Гаражей и Баржи замечены Пиявки-Бухгалтеры. Тащите крупняк вдвоём!",
                    "Квота закрыта. Осталась одна смена до встречи с руководством.",
                    "Баланс не сошёлся! Люк бытовки открывается!",
                    new[] { "Рыбнадзор-Фантом", "Камышник-Шептун", "Пиявка-Бухгалтер" }),
                (4, "Смена 4: Аврал перед ревизией", 750, 780f, false,
                    "В Глубокой Яме шевелится Тягун-Омутник! Включайте прожектор и держите Репку крепче!",
                    "Бригада прошла все проверки! Готовьтесь к финальной смене с Гендиром-01!",
                    "До премии оставался шаг, но вы не дотянули. Списание!",
                    new[] { "Рыбнадзор-Фантом", "Камышник-Шептун", "Пиявка-Бухгалтер", "Тягун-Омутник" }),
                (5, "Смена 5: ФИНАЛ — ЛИКВИДАЦИЯ ЮРЛИЦА", 1200, 900f, true,
                    "ТРЕВОГА! В Глубокой Яме всплыл Мега-Сом «Гендир-01» (320 кг)! Вытяните его Репкой и сдайте на весы!",
                    "ЛИКВИДАЦИЯ ЮРЛИЦА ЗАВЕРШЕНА! Гендир-01 на весах! Вы свободны с золотым парашютом!",
                    "Гендир-01 продлил ваш контракт ещё на 99 лет...",
                    new[] { "Босс: Мега-Сом «Гендир-01»", "Тягун-Омутник", "Камышник-Шептун" })
            };

            List<ShiftConfigSO> list = new List<ShiftConfigSO>(specs.Length);
            for (int i = 0; i < specs.Length; i++)
            {
                var s = specs[i];
                string path = $"{SoRoot}/Shifts/Shift_{s.Item1:D2}.asset";
                ShiftConfigSO asset = LoadOrCreateAsset<ShiftConfigSO>(path);
                asset.shiftNumber = s.Item1;
                asset.shiftTitle = s.Item2;
                asset.baseQuotaRubles = s.Item3;
                asset.durationSeconds = s.Item4;
                asset.isBossShift = s.Item5;
                asset.zinaidaStartLine = s.Item6;
                asset.zinaidaSuccessLine = s.Item7;
                asset.zinaidaFailLine = s.Item8;
                asset.activeThreats = s.Item9;
                EditorUtility.SetDirty(asset);
                list.Add(asset);
            }

            return list;
        }

        private static GameDatabaseSO GenerateGameDatabase(List<FishDataSO> fishes, List<ShopItemSO> items, List<ShiftConfigSO> shifts)
        {
            GameDatabaseSO db = LoadOrCreateAsset<GameDatabaseSO>($"{SoRoot}/Database/GameDatabase.asset");
            db.fishes = new List<FishDataSO>(fishes);
            db.shopItems = new List<ShopItemSO>(items);
            db.shifts = new List<ShiftConfigSO>(shifts);
            db.AssignSequentialNetIds();
            EditorUtility.SetDirty(db);
            return db;
        }

        private static SfxLibrarySO GenerateSfxLibrary()
        {
            SfxLibrarySO lib = LoadOrCreateAsset<SfxLibrarySO>($"{SoRoot}/Database/SfxLibrary.asset");
            SerializedObject so = new SerializedObject(lib);

            AssignClip(so, "rodCastWhoosh", "Assets/_Project/Audio/SFX/sfx_rod_cast_whoosh.wav");
            AssignClip(so, "waterSplashSmall", "Assets/_Project/Audio/SFX/sfx_water_splash_small.wav");
            AssignClip(so, "waterSplashHeavy", "Assets/_Project/Audio/SFX/sfx_water_splash_heavy.wav");
            AssignClip(so, "biteAlert", "Assets/_Project/Audio/SFX/sfx_bite_alert.wav");
            AssignClip(so, "reelTick", "Assets/_Project/Audio/SFX/sfx_reel_tick.wav");
            AssignClip(so, "lineTensionCreak", "Assets/_Project/Audio/SFX/sfx_line_tension_creak.wav");
            AssignClip(so, "lineSnap", "Assets/_Project/Audio/SFX/sfx_line_snap.wav");
            AssignClip(so, "catchFanfare", "Assets/_Project/Audio/SFX/sfx_catch_fanfare.wav");
            AssignClip(so, "ragdollBonk", "Assets/_Project/Audio/SFX/sfx_ragdoll_bonk.wav");
            AssignClip(so, "eelShock", "Assets/_Project/Audio/SFX/sfx_eel_shock.wav");
            AssignClip(so, "boatCreak", "Assets/_Project/Audio/SFX/sfx_boat_creak.wav");
            AssignClip(so, "boatMotorLoop", "Assets/_Project/Audio/SFX/sfx_boat_motor_loop.wav");
            AssignClip(so, "scaleWeighDing", "Assets/_Project/Audio/SFX/sfx_scale_weigh_ding.wav");
            AssignClip(so, "shiftSiren", "Assets/_Project/Audio/SFX/sfx_shift_siren.wav");
            AssignClip(so, "uiClick", "Assets/_Project/Audio/SFX/sfx_ui_click.wav");
            AssignClip(so, "defibZap", "Assets/_Project/Audio/SFX/sfx_defib_zap.wav");
            AssignClip(so, "swampDayLoop", "Assets/_Project/Audio/Music/amb_swamp_day_loop.wav");
            AssignClip(so, "swampNightLoop", "Assets/_Project/Audio/Music/amb_swamp_night_loop.wav");

            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(lib);
            return lib;
        }

        private static void AssignClip(SerializedObject so, string propName, string assetPath)
        {
            AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(assetPath);
            SerializedProperty prop = so.FindProperty(propName);
            if (prop != null && clip != null)
            {
                prop.objectReferenceValue = clip;
            }
        }

        #endregion

        #region 2. Materials & Prefabs Auto-Generation

        private static Material GenerateWaterMaterial()
        {
            Shader shader = Shader.Find("ZAO/SwampWater_Gerstner");
            if (shader == null)
            {
                shader = Shader.Find("Universal Render Pipeline/Lit");
            }

            Material mat = AssetDatabase.LoadAssetAtPath<Material>(MatWaterPath);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, MatWaterPath);
            }
            else
            {
                mat.shader = shader;
            }

            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Mesh EnsureWaterMeshAsset()
        {
            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(WaterMeshPath);
            if (existing != null)
            {
                return existing;
            }

            const int grid = 128;
            const float size = 400f;
            int vertsPerSide = grid + 1;
            Vector3[] verts = new Vector3[vertsPerSide * vertsPerSide];
            Vector2[] uvs = new Vector2[verts.Length];
            int[] tris = new int[grid * grid * 6];

            float half = size * 0.5f;
            float step = size / grid;

            for (int z = 0; z < vertsPerSide; z++)
            {
                for (int x = 0; x < vertsPerSide; x++)
                {
                    int idx = z * vertsPerSide + x;
                    verts[idx] = new Vector3(-half + x * step, 0f, -half + z * step);
                    uvs[idx] = new Vector2(x / (float)grid, z / (float)grid);
                }
            }

            int t = 0;
            for (int z = 0; z < grid; z++)
            {
                for (int x = 0; x < grid; x++)
                {
                    int i0 = z * vertsPerSide + x;
                    int i1 = i0 + 1;
                    int i2 = i0 + vertsPerSide;
                    int i3 = i2 + 1;

                    tris[t++] = i0;
                    tris[t++] = i2;
                    tris[t++] = i1;
                    tris[t++] = i1;
                    tris[t++] = i2;
                    tris[t++] = i3;
                }
            }

            Mesh mesh = new Mesh { name = "Mesh_SwampWater400x400" };
            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            AssetDatabase.CreateAsset(mesh, WaterMeshPath);
            return mesh;
        }

        private static GameObject GenerateBobberPrefab()
        {
            GameObject root = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            root.name = "FishingBobber";
            root.transform.localScale = Vector3.one * 0.22f;
            ApplyTintMaterial(root, new Color(0.95f, 0.22f, 0.12f));

            root.AddComponent<NetworkObject>();
            root.AddComponent<NetworkTransform>();
            Rigidbody rb = root.AddComponent<Rigidbody>();
            rb.mass = 0.25f;
            root.AddComponent<FishingBobber>();

            return SaveAndDestroyPrefab(root, $"{PrefabRoot}/FishingBobber.prefab");
        }

        private static GameObject GeneratePlayerPrefab(GameDatabaseSO database, GameObject bobberPrefab)
        {
            GameObject root = new GameObject("Player_ZAO");
            root.AddComponent<NetworkObject>();
            CharacterController cc = root.AddComponent<CharacterController>();
            cc.height = 1.8f;
            cc.radius = 0.35f;
            cc.center = new Vector3(0f, 0.9f, 0f);

            root.AddComponent<ClientNetworkTransform>();
            root.AddComponent<DeckRelativeSync>();
            PlayerVoiceNoiseEmitter voiceEmitter = root.AddComponent<PlayerVoiceNoiseEmitter>();
            FirstPersonPlayerController fp = root.AddComponent<FirstPersonPlayerController>();
            root.AddComponent<PlayerHealthAndRagdoll>();
            FishingRodController rod = root.AddComponent<FishingRodController>();
            root.AddComponent<RepkaChainHelper>();
            PlayerCarryController carry = root.AddComponent<PlayerCarryController>();

            // Camera Pivot + Camera + Flashlight + First-Person Rod Visual
            GameObject camPivot = new GameObject("CameraPivot");
            camPivot.transform.SetParent(root.transform, false);
            camPivot.transform.localPosition = new Vector3(0f, 1.62f, 0f);

            Camera cam = camPivot.AddComponent<Camera>();
            camPivot.tag = "MainCamera";
            cam.fieldOfView = 82f;
            cam.nearClipPlane = 0.08f;
            camPivot.AddComponent<AudioListener>();

            GameObject flashObj = new GameObject("Flashlight");
            flashObj.transform.SetParent(camPivot.transform, false);
            Light flashLight = flashObj.AddComponent<Light>();
            flashLight.type = LightType.Spot;
            flashLight.range = 32f;
            flashLight.spotAngle = 48f;
            flashLight.intensity = 4.5f;
            flashLight.color = new Color(1.0f, 0.95f, 0.84f);
            flashLight.enabled = false;

            GameObject rodVisual = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            rodVisual.name = "FishingRodVisual";
            DestroyImmediate(rodVisual.GetComponent<Collider>());
            rodVisual.transform.SetParent(camPivot.transform, false);
            rodVisual.transform.localPosition = new Vector3(0.32f, -0.25f, 0.85f);
            rodVisual.transform.localRotation = Quaternion.Euler(72f, 0f, 0f);
            rodVisual.transform.localScale = new Vector3(0.03f, 0.9f, 0.03f);
            ApplyTintMaterial(rodVisual, new Color(0.28f, 0.22f, 0.16f));

            GameObject rodTip = new GameObject("RodTip");
            rodTip.transform.SetParent(rodVisual.transform, false);
            rodTip.transform.localPosition = new Vector3(0f, 1.0f, 0f);

            LineRenderer lineRenderer = root.AddComponent<LineRenderer>();
            lineRenderer.startWidth = 0.015f;
            lineRenderer.endWidth = 0.012f;
            lineRenderer.useWorldSpace = true;
            lineRenderer.material = new Material(Shader.Find("Sprites/Default"));
            lineRenderer.startColor = Color.white;
            lineRenderer.endColor = new Color(0.85f, 0.95f, 1f, 0.85f);

            // Attach character visuals (FBX if found, otherwise stylized fallback capsule)
            string[] charPaths =
            {
                "Assets/_Project/Art/Characters/01_Igor/Igor.fbx",
                "Assets/_Project/Art/Characters/02_Nekit/Nekit.fbx",
                "Assets/_Project/Art/Characters/03_Naruto/Naruto.fbx",
                "Assets/_Project/Art/Characters/04_UNTR/UNTR.fbx",
                "Assets/_Project/Art/Characters/05_Eldar/Eldar.fbx",
                "Assets/_Project/Art/Characters/06_Sparta/Sparta.fbx"
            };

            GameObject visualsRoot = new GameObject("CharacterVisuals");
            visualsRoot.transform.SetParent(root.transform, false);
            bool anyFbxFound = false;
            for (int i = 0; i < charPaths.Length; i++)
            {
                GameObject fbx = AssetDatabase.LoadAssetAtPath<GameObject>(charPaths[i]);
                if (fbx != null)
                {
                    GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(fbx);
                    inst.name = $"CharModel_{i}";
                    inst.transform.SetParent(visualsRoot.transform, false);
                    inst.SetActive(i == 0);
                    anyFbxFound = true;
                }
            }

            if (!anyFbxFound)
            {
                GameObject fallback = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                fallback.name = "FallbackBodyVisual";
                DestroyImmediate(fallback.GetComponent<Collider>());
                fallback.transform.SetParent(visualsRoot.transform, false);
                fallback.transform.localPosition = new Vector3(0f, 0.9f, 0f);
                ApplyTintMaterial(fallback, new Color(0.92f, 0.45f, 0.12f));
            }

            // Wire serialized fields cleanly
            SetSerializedField(fp, "playerCamera", cam);
            SetSerializedField(fp, "cameraPivot", camPivot.transform);
            SetSerializedField(fp, "flashlightLight", flashLight);
            SetSerializedField(carry, "cameraPivot", camPivot.transform);
            SetSerializedField(voiceEmitter, "headTransform", camPivot.transform);
            SetSerializedField(rod, "gameDatabase", database);
            SetSerializedField(rod, "rodTipTransform", rodTip.transform);
            SetSerializedField(rod, "bobberPrefab", bobberPrefab != null ? bobberPrefab.GetComponent<NetworkObject>() : null);
            SetSerializedField(rod, "fishingLineRenderer", lineRenderer);

            return SaveAndDestroyPrefab(root, $"{PrefabRoot}/Player_ZAO.prefab");
        }

        private static GameObject GenerateBoatPrefab()
        {
            GameObject root = new GameObject("Boat_Kazanka");
            root.AddComponent<NetworkObject>();
            root.AddComponent<NetworkTransform>();
            Rigidbody rb = root.AddComponent<Rigidbody>();
            rb.mass = 220f;

            GameObject fbx = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Art/Boat/Boat_Kazanka.fbx");
            if (fbx != null)
            {
                GameObject model = (GameObject)PrefabUtility.InstantiatePrefab(fbx);
                model.name = "HullModel";
                model.transform.SetParent(root.transform, false);
            }
            else
            {
                GameObject hull = GameObject.CreatePrimitive(PrimitiveType.Cube);
                hull.name = "HullFallback";
                hull.transform.SetParent(root.transform, false);
                hull.transform.localScale = new Vector3(1.8f, 0.6f, 4.6f);
                ApplyTintMaterial(hull, new Color(0.24f, 0.35f, 0.38f));
            }

            BoxCollider hullCol = root.AddComponent<BoxCollider>();
            hullCol.size = new Vector3(1.75f, 0.65f, 4.5f);
            hullCol.center = new Vector3(0f, 0.1f, 0f);

            // BoatDeckVolume trigger for DeckRelativeSync & dynamic weight tracking
            GameObject deckVol = new GameObject("BoatDeckVolume");
            deckVol.transform.SetParent(root.transform, false);
            BoxCollider deckTrigger = deckVol.AddComponent<BoxCollider>();
            deckTrigger.isTrigger = true;
            deckTrigger.size = new Vector3(1.65f, 2.2f, 4.2f);
            deckTrigger.center = new Vector3(0f, 1.15f, 0f);

            BoatBuoyancyController buoyancy = root.AddComponent<BoatBuoyancyController>();
            BoatHelmController helm = root.AddComponent<BoatHelmController>();

            GameObject helmSeat = new GameObject("HelmSeat");
            helmSeat.transform.SetParent(root.transform, false);
            helmSeat.transform.localPosition = new Vector3(0f, 0.65f, -1.35f);

            GameObject spotObj = new GameObject("BowSpotlight");
            spotObj.transform.SetParent(root.transform, false);
            spotObj.transform.localPosition = new Vector3(0f, 0.85f, 2.1f);
            Light spot = spotObj.AddComponent<Light>();
            spot.type = LightType.Spot;
            spot.range = 48f;
            spot.spotAngle = 55f;
            spot.intensity = 7f;
            spot.color = new Color(1.0f, 0.96f, 0.82f);
            spot.enabled = false;

            SetSerializedField(helm, "buoyancyController", buoyancy);
            SetSerializedField(helm, "helmSeatTransform", helmSeat.transform);
            SetSerializedField(helm, "bowSpotlight", spot);

            return SaveAndDestroyPrefab(root, $"{PrefabRoot}/Boat_Kazanka.prefab");
        }

        private static Dictionary<string, GameObject> GenerateCatchPrefabs()
        {
            var specs = new[]
            {
                ("Fish_Fridge", "Assets/_Project/Art/Fish/Fish_Fridge.fbx", new Vector3(0.9f, 1.3f, 0.8f), new Color(0.82f, 0.88f, 0.90f), 115f, true, true),
                ("Fish_CatfishLawyer", "Assets/_Project/Art/Fish/Fish_CatfishLawyer.fbx", new Vector3(0.7f, 0.6f, 2.1f), new Color(0.22f, 0.25f, 0.30f), 68f, false, true),
                ("Fish_EelWire", "Assets/_Project/Art/Fish/Fish_EelWire.fbx", new Vector3(0.3f, 0.3f, 1.5f), new Color(0.95f, 0.82f, 0.15f), 12f, false, false),
                ("Fish_SquidTax", "Assets/_Project/Art/Fish/Fish_SquidTax.fbx", new Vector3(0.8f, 0.7f, 1.6f), new Color(0.68f, 0.35f, 0.45f), 55f, false, true),
                ("Prop_RoosterBox", "Assets/_Project/Art/Props/Prop_RoosterBox.fbx", new Vector3(0.75f, 0.65f, 0.75f), new Color(0.76f, 0.56f, 0.32f), 22f, false, false)
            };

            Dictionary<string, GameObject> result = new Dictionary<string, GameObject>();
            foreach (var s in specs)
            {
                GameObject root = new GameObject(s.Item1);
                root.AddComponent<NetworkObject>();
                root.AddComponent<NetworkTransform>();
                Rigidbody rb = root.AddComponent<Rigidbody>();
                rb.mass = s.Item5;
                BoxCollider col = root.AddComponent<BoxCollider>();
                col.size = s.Item3;

                GameObject fbx = AssetDatabase.LoadAssetAtPath<GameObject>(s.Item2);
                if (fbx != null)
                {
                    GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(fbx);
                    inst.transform.SetParent(root.transform, false);
                }
                else
                {
                    GameObject fallback = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    DestroyImmediate(fallback.GetComponent<Collider>());
                    fallback.transform.SetParent(root.transform, false);
                    fallback.transform.localScale = s.Item3;
                    ApplyTintMaterial(fallback, s.Item4);
                }

                CarryableItem carry = root.AddComponent<CarryableItem>();
                GameObject hLeft = new GameObject("HandleLeft");
                hLeft.transform.SetParent(root.transform, false);
                hLeft.transform.localPosition = new Vector3(0f, 0.15f, s.Item3.z * 0.45f);

                GameObject hRight = new GameObject("HandleRight");
                hRight.transform.SetParent(root.transform, false);
                hRight.transform.localPosition = new Vector3(0f, 0.15f, -s.Item3.z * 0.45f);

                SetSerializedField(carry, "massKg", s.Item5);
                SetSerializedField(carry, "isMetalOrHeavySink", s.Item6);
                SetSerializedField(carry, "requiresTwoPlayers", s.Item7);
                SetSerializedField(carry, "handleLeft", hLeft.transform);
                SetSerializedField(carry, "handleRight", hRight.transform);

                result[s.Item1] = SaveAndDestroyPrefab(root, $"{PrefabRoot}/{s.Item1}.prefab");
            }

            return result;
        }

        private static void BindCatchPrefabsToFishData(List<FishDataSO> fishes, Dictionary<string, GameObject> prefabs)
        {
            GameObject defaultSmall = prefabs["Fish_EelWire"];
            for (int i = 0; i < fishes.Count; i++)
            {
                FishDataSO f = fishes[i];
                if (f == null) continue;

                if (f.id.Contains("fridge") || f.id.Contains("safe") || f.id.Contains("radiator"))
                    f.worldPrefab = prefabs["Fish_Fridge"];
                else if (f.id.Contains("catfish") || f.id.Contains("sturgeon") || f.id.Contains("boss"))
                    f.worldPrefab = prefabs["Fish_CatfishLawyer"];
                else if (f.id.Contains("squid") || f.id.Contains("jelly"))
                    f.worldPrefab = prefabs["Fish_SquidTax"];
                else if (f.id.Contains("rooster"))
                    f.worldPrefab = prefabs["Prop_RoosterBox"];
                else
                    f.worldPrefab = defaultSmall;

                EditorUtility.SetDirty(f);
            }
        }

        private static List<GameObject> GenerateThreatAndBossPrefabs(List<FishDataSO> fishes)
        {
            List<GameObject> list = new List<GameObject>();

            list.Add(CreateThreatPrefab<FishInspectorPhantomAI>("Threat_FishInspector", new Vector3(1.6f, 1.4f, 3.2f), new Color(0.15f, 0.25f, 0.55f), addSiren: true));
            list.Add(CreateThreatPrefab<ReedWhispererAI>("Threat_ReedWhisperer", new Vector3(0.9f, 2.2f, 0.9f), new Color(0.14f, 0.22f, 0.14f), addSiren: false));
            list.Add(CreateThreatPrefab<AccountantLeechAI>("Threat_AccountantLeech", new Vector3(0.5f, 0.4f, 1.0f), new Color(0.38f, 0.12f, 0.18f), addSiren: false));
            list.Add(CreateThreatPrefab<AbyssPullerAI>("Threat_AbyssPuller", new Vector3(1.2f, 4.5f, 1.2f), new Color(0.10f, 0.18f, 0.22f), addSiren: false));

            GameObject bossPrefab = CreateThreatPrefab<BossGendir01AI>("Boss_Gendir01", new Vector3(2.8f, 2.2f, 6.5f), new Color(0.18f, 0.22f, 0.16f), addSiren: false);
            BossGendir01AI bossAi = bossPrefab.GetComponent<BossGendir01AI>();
            if (bossAi != null && fishes.Count > 0)
            {
                FishDataSO bossFish = fishes[fishes.Count - 1];
                SetSerializedField(bossAi, "bossFishData", bossFish);
                SetSerializedField(bossAi, "bossCarcassPrefab", bossFish.worldPrefab);
                EditorUtility.SetDirty(bossPrefab);
            }

            list.Add(bossPrefab);
            return list;
        }

        private static GameObject CreateThreatPrefab<T>(string name, Vector3 scale, Color color, bool addSiren) where T : ThreatBaseAI
        {
            GameObject root = new GameObject(name);
            root.AddComponent<NetworkObject>();
            root.AddComponent<NetworkTransform>();

            GameObject visual = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            visual.name = "Visual";
            visual.transform.SetParent(root.transform, false);
            visual.transform.localScale = scale;
            visual.transform.localPosition = new Vector3(0f, scale.y * 0.5f, 0f);
            ApplyTintMaterial(visual, color);

            T ai = root.AddComponent<T>();
            if (addSiren)
            {
                GameObject sirenObj = new GameObject("SirenLight");
                sirenObj.transform.SetParent(root.transform, false);
                sirenObj.transform.localPosition = new Vector3(0f, scale.y + 0.5f, 0f);
                Light light = sirenObj.AddComponent<Light>();
                light.type = LightType.Point;
                light.range = 16f;
                light.intensity = 4f;
                SetSerializedField(ai, "sirenLight", light);
            }

            return SaveAndDestroyPrefab(root, $"{PrefabRoot}/{name}.prefab");
        }

        private static NetworkPrefabsList GenerateNetworkPrefabsList(List<GameObject> prefabs)
        {
            NetworkPrefabsList list = LoadOrCreateAsset<NetworkPrefabsList>(NetPrefabsListPath);
            while (list.PrefabList.Count > 0)
            {
                list.Remove(list.PrefabList[0]);
            }

            for (int i = 0; i < prefabs.Count; i++)
            {
                if (prefabs[i] != null)
                {
                    list.Add(new NetworkPrefab { Prefab = prefabs[i] });
                }
            }

            EditorUtility.SetDirty(list);
            return list;
        }

        #endregion

        #region 3. Main Scene Construction Helpers

        private static void BuildPierBaseIsland(GameDatabaseSO database)
        {
            GameObject pierRoot = new GameObject("Zone01_PierBase");

            GameObject pierFbx = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Art/Environment/Base_PierAndBooth.fbx");
            if (pierFbx != null)
            {
                GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(pierFbx);
                inst.transform.SetParent(pierRoot.transform, false);
            }
            else
            {
                // Clean playable fallback Pier + Booth + Wooden Jetty
                GameObject island = GameObject.CreatePrimitive(PrimitiveType.Cube);
                island.name = "PierIslandGround";
                island.transform.SetParent(pierRoot.transform, false);
                island.transform.position = new Vector3(0f, 0.25f, -6f);
                island.transform.localScale = new Vector3(22f, 1.5f, 18f);
                ApplyTintMaterial(island, new Color(0.28f, 0.24f, 0.18f));

                GameObject jetty = GameObject.CreatePrimitive(PrimitiveType.Cube);
                jetty.name = "WoodenPierJetty";
                jetty.transform.SetParent(pierRoot.transform, false);
                jetty.transform.position = new Vector3(0f, 0.75f, 7f);
                jetty.transform.localScale = new Vector3(7f, 0.4f, 12f);
                ApplyTintMaterial(jetty, new Color(0.42f, 0.30f, 0.18f));

                GameObject booth = GameObject.CreatePrimitive(PrimitiveType.Cube);
                booth.name = "ZAO_DispatchBooth";
                booth.transform.SetParent(pierRoot.transform, false);
                booth.transform.position = new Vector3(-5.5f, 2.6f, -5.5f);
                booth.transform.localScale = new Vector3(4.5f, 3.2f, 4.0f);
                ApplyTintMaterial(booth, new Color(0.75f, 0.42f, 0.18f));
            }

            // Bunker Scales Delivery Zone
            GameObject scalesObj = GameObject.CreatePrimitive(PrimitiveType.Cube);
            scalesObj.name = "BunkerScalesDeliveryZone";
            scalesObj.transform.SetParent(pierRoot.transform, false);
            scalesObj.transform.position = new Vector3(4.5f, 1.15f, -3.5f);
            scalesObj.transform.localScale = new Vector3(3.2f, 0.35f, 3.2f);
            ApplyTintMaterial(scalesObj, new Color(0.85f, 0.70f, 0.15f));
            scalesObj.AddComponent<NetworkObject>();
            BoxCollider trigger = scalesObj.AddComponent<BoxCollider>();
            trigger.isTrigger = true;
            trigger.size = new Vector3(1.1f, 4f, 1.1f);
            trigger.center = new Vector3(0f, 2f, 0f);
            ScalesDeliveryZone scales = scalesObj.AddComponent<ScalesDeliveryZone>();
            SetSerializedField(scales, "gameDatabase", database);

            // Shop Terminal «ЗАО-Снаб»
            GameObject shopObj = GameObject.CreatePrimitive(PrimitiveType.Cube);
            shopObj.name = "ZAO_Snab_ShopTerminal";
            shopObj.transform.SetParent(pierRoot.transform, false);
            shopObj.transform.position = new Vector3(-2.5f, 1.9f, -3.2f);
            shopObj.transform.localScale = new Vector3(1.1f, 1.8f, 0.7f);
            ApplyTintMaterial(shopObj, new Color(0.18f, 0.55f, 0.42f));
            shopObj.AddComponent<NetworkObject>();
            ShopTerminalController shop = shopObj.AddComponent<ShopTerminalController>();
            SetSerializedField(shop, "gameDatabase", database);

            GameObject dropPoint = new GameObject("ShopDeliveryDropPoint");
            dropPoint.transform.SetParent(pierRoot.transform, false);
            dropPoint.transform.position = new Vector3(0f, 1.2f, -1.5f);
            SetSerializedField(shop, "deliveryDropPoint", dropPoint.transform);
        }

        private static void BuildFiveZonesAndLandmarks(GameDatabaseSO database)
        {
            GameObject zonesRoot = new GameObject("FishingZones_GniloyZaton");

            CreateFishingZone(zonesRoot.transform, FishingZoneId.Pier, "Причал ЗАО", new Vector3(0f, 0f, 18f), new Vector3(45f, 12f, 35f), 2.5f, database);
            CreateFishingZone(zonesRoot.transform, FishingZoneId.ReedShallows, "Камышовая Отмель", new Vector3(-68f, 0f, 40f), new Vector3(60f, 12f, 60f), 3.0f, database);
            CreateFishingZone(zonesRoot.transform, FishingZoneId.FloodedGarages, "Затопленные Гаражи", new Vector3(78f, 0f, 55f), new Vector3(65f, 12f, 65f), 6.0f, database);
            CreateFishingZone(zonesRoot.transform, FishingZoneId.AccountingBarge, "Баржа Бухгалтерии", new Vector3(-65f, 0f, 125f), new Vector3(65f, 12f, 65f), 9.5f, database);
            CreateFishingZone(zonesRoot.transform, FishingZoneId.DeepPit, "Глубокая Яма (Омут Начальства)", new Vector3(10f, 0f, 165f), new Vector3(85f, 15f, 75f), 20.0f, database);

            // Visual landmarks for orientation in fog
            CreateLandmarkProp(zonesRoot.transform, "Landmark_FloodedGarageRoof_A", new Vector3(75f, 1.2f, 52f), new Vector3(8f, 3.5f, 6f), new Color(0.45f, 0.34f, 0.28f));
            CreateLandmarkProp(zonesRoot.transform, "Landmark_FloodedGarageRoof_B", new Vector3(86f, 0.9f, 60f), new Vector3(7f, 2.8f, 6f), new Color(0.38f, 0.32f, 0.28f));
            CreateLandmarkProp(zonesRoot.transform, "Landmark_AccountingBargeHull", new Vector3(-65f, 1.6f, 125f), new Vector3(10f, 4.2f, 22f), new Color(0.48f, 0.24f, 0.16f));
            CreateLandmarkProp(zonesRoot.transform, "Landmark_ReedIsland", new Vector3(-70f, 0.3f, 40f), new Vector3(14f, 1.2f, 12f), new Color(0.24f, 0.36f, 0.18f));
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

        private static void CreateLandmarkProp(Transform parent, string name, Vector3 pos, Vector3 scale, Color color)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.transform.localScale = scale;
            ApplyTintMaterial(go, color);
        }

        private static void BuildSceneManagers(GameDatabaseSO database, SfxLibrarySO sfxLibrary, Light sunLight, WaveHeightProvider waveProvider)
        {
            GameObject managersRoot = new GameObject("--- ZAO MANAGERS ---");

            // NetworkManager + UnityTransport + PlayerPrefab + NetworkPrefabsList
            GameObject netMgrObj = new GameObject("NetworkManager");
            netMgrObj.transform.SetParent(managersRoot.transform, false);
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

            // Session & Vivox
            GameObject sessionObj = new GameObject("NetworkSessionManager");
            sessionObj.transform.SetParent(managersRoot.transform, false);
            sessionObj.AddComponent<NetworkSessionManager>();
            sessionObj.AddComponent<VivoxProximityVoiceManager>();

            // Networked Gameplay Managers (each with NetworkObject)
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

            // Local Core / Atmosphere / Graphics / Audio / Save / Juice
            GameObject coreObj = new GameObject("CoreSystems");
            coreObj.transform.SetParent(managersRoot.transform, false);
            DayNightAtmosphereController atmo = coreObj.AddComponent<DayNightAtmosphereController>();
            coreObj.AddComponent<GraphicsPresetManager>();
            AudioManager audioMgr = coreObj.AddComponent<AudioManager>();
            coreObj.AddComponent<SaveProgressManager>();
            coreObj.AddComponent<GameJuiceController>();

            SetSerializedField(atmo, "directionalLight", sunLight);
            SetSerializedField(atmo, "waveHeightProvider", waveProvider);
            SetSerializedField(shiftMgr, "gameDatabase", database);
            SetSerializedField(shiftMgr, "atmosphereController", atmo);
            SetSerializedField(audioMgr, "sfxLibrary", sfxLibrary);
        }

        private static void BuildSceneUICanvas(GameDatabaseSO database)
        {
            GameObject canvasObj = new GameObject("ZAO_UI_Canvas");
            Canvas canvas = canvasObj.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            CanvasScaler scaler = canvasObj.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            canvasObj.AddComponent<GraphicRaycaster>();

            SettingsMenuUI settings = canvasObj.AddComponent<SettingsMenuUI>();
            MainMenuAndLobbyUI lobby = canvasObj.AddComponent<MainMenuAndLobbyUI>();
            canvasObj.AddComponent<GameHudUI>();
            ShopAndEncyclopediaUI shopEnc = canvasObj.AddComponent<ShopAndEncyclopediaUI>();

            SetSerializedField(lobby, "settingsMenu", settings);
            SetSerializedField(shopEnc, "gameDatabase", database);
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

        #endregion

        #region Utility Helpers

        private static void EnsureDirectories()
        {
            string[] dirs =
            {
                $"{SoRoot}/Database",
                $"{SoRoot}/Fish",
                $"{SoRoot}/ShopItems",
                $"{SoRoot}/Shifts",
                PrefabRoot,
                "Assets/_Project/Art/Materials",
                "Assets/_Project/Scenes"
            };

            foreach (string d in dirs)
            {
                if (!Directory.Exists(d))
                {
                    Directory.CreateDirectory(d);
                }
            }
        }

        private static T LoadOrCreateAsset<T>(string assetPath) where T : ScriptableObject
        {
            T existing = AssetDatabase.LoadAssetAtPath<T>(assetPath);
            if (existing != null)
            {
                return existing;
            }

            T created = ScriptableObject.CreateInstance<T>();
            AssetDatabase.CreateAsset(created, assetPath);
            return created;
        }

        private static GameObject SaveAndDestroyPrefab(GameObject instance, string prefabPath)
        {
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(instance, prefabPath);
            UnityEngine.Object.DestroyImmediate(instance);
            return prefab;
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

        private static void ApplyTintMaterial(GameObject target, Color color)
        {
            Renderer r = target.GetComponent<Renderer>();
            if (r == null) return;

            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Material mat = new Material(urpLit) { color = color };
            r.sharedMaterial = mat;
        }

        private static void DestroyImmediate(UnityEngine.Object obj)
        {
            if (obj != null)
            {
                UnityEngine.Object.DestroyImmediate(obj);
            }
        }

        #endregion
    }
}
#endif
