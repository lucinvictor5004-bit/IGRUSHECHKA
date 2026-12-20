#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using ZaoLastCatch.Boat;
using ZaoLastCatch.Core;
using ZaoLastCatch.Creatures;
using ZaoLastCatch.Economy;
using ZaoLastCatch.Player;
using ZaoLastCatch.UI;

namespace ZaoLastCatch.Editor
{
    /// <summary>
    /// Step 6 Content & Balance Generator for «ЗАО ПОСЛЕДНИЙ УЛОВ».
    /// Creates/updates:
    /// - EconomyConfig.asset, BoatConfig.asset, ThreatConfig.asset in ScriptableObjects/Configs/
    /// - 20 distinct FishDataSO assets in ScriptableObjects/Fish/
    /// - 10 meaningful ShopItemSO upgrades in ScriptableObjects/Shop/
    /// - Registers all 20 fish & 10 shop items into GameDatabase.asset with deterministic NetIds
    /// - Wires FunnySystemsController & GhostSpectatorController onto Player_ZAO.prefab,
    ///   BoatConfig onto Boat_Kazanka.prefab, ThreatConfig onto Threat/Boss prefabs,
    ///   and EconomyConfig + DebugCheatMenuUI into GniloyZaton_Main.unity.
    /// </summary>
    public static class Step6ContentGenerator
    {
        private const string SoRoot = "Assets/_Project/ScriptableObjects";
        private const string ConfigsDir = SoRoot + "/Configs";
        private const string FishDir = SoRoot + "/Fish";
        private const string ShopDir = SoRoot + "/Shop";
        private const string ShiftsDir = SoRoot + "/Shifts";
        private const string DatabasePath = SoRoot + "/Database/GameDatabase.asset";
        private const string PrefabRoot = "Assets/_Project/Prefabs";
        private const string MainScenePath = "Assets/_Project/Scenes/GniloyZaton_Main.unity";

        private struct FishSpec
        {
            public string FileName;
            public string Id;
            public string DisplayName;
            public string Description;
            public FishWeightCategory WeightCategory;
            public FishRarity Rarity;
            public FishFightPattern FightPattern;
            public float MassKg;
            public Vector2 WeightRangeKg;
            public int PriceRubles;
            public float PullResistance;
            public float FishStamina;
            public float ThrashFrequency;
            public Vector2 BiteTimeSec;
            public Vector2 ReelTimeSec;
            public FishingZoneId[] Zones;
            public TimeOfDayFlags TimeMask;
            public FishUniqueEffect UniqueEffect;
            public bool SinksInWater;
            public bool IsFunnyTrash;
            public string PrefabName;
        }

        private struct ShopSpec
        {
            public string FileName;
            public string Id;
            public ShopItemCategory Category;
            public string DisplayName;
            public string Description;
            public int PriceRubles;
            public int RequiredShift;
            public bool IsConsumable;
            public float WeightKg;
            public float PrimaryBonus;
            public float SecondaryBonus;
            public string BonusTag;
        }

        [MenuItem("Tools/ZAO Last Catch/Step 6/Generate All Step 6 Assets (Configs + 20 Fish + 10 Shop)", priority = 600)]
        public static void GenerateAllStep6Assets()
        {
            Debug.Log("[Step6ContentGenerator] === Generating Step 6 Configs, 20 Fish, 10 Shop Upgrades ===");
            EnsureDirectories();

            EconomyConfigSO economyConfig = CreateOrLoadAsset<EconomyConfigSO>($"{ConfigsDir}/EconomyConfig.asset");
            ConfigureEconomyConfig(economyConfig);

            BoatConfigSO boatConfig = CreateOrLoadAsset<BoatConfigSO>($"{ConfigsDir}/BoatConfig.asset");
            ConfigureBoatConfig(boatConfig);

            ThreatConfigSO threatConfig = CreateOrLoadAsset<ThreatConfigSO>($"{ConfigsDir}/ThreatConfig.asset");
            ConfigureThreatConfig(threatConfig);

            List<FishDataSO> fishes = Generate20FishSpecies();
            List<ShopItemSO> shopItems = Generate10ShopUpgrades();
            List<ShiftConfigSO> shifts = UpdateShiftConfigs(economyConfig);

            GameDatabaseSO database = CreateOrLoadAsset<GameDatabaseSO>(DatabasePath);
            database.fishes = fishes;
            database.shopItems = shopItems;
            if (shifts.Count > 0)
            {
                database.shifts = shifts;
            }
            database.AssignSequentialNetIds();
            EditorUtility.SetDirty(database);

            WirePrefabs(boatConfig, threatConfig);
            WireMainSceneIfExists(database, economyConfig);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log($"[Step6ContentGenerator] Complete: 3 Configs, {fishes.Count} Fish, {shopItems.Count} Shop Items, {shifts.Count} Shifts registered in GameDatabase.asset.");
        }

        #region Config Assets

        private static void ConfigureEconomyConfig(EconomyConfigSO cfg)
        {
            cfg.baseQuotasPerShift = new[] { 250, 500, 900, 1450, 2200 };
            cfg.shiftDurationSeconds = 780f;
            cfg.briefingDurationSeconds = 15f;
            cfg.sirenWarningSeconds = 60f;
            cfg.evaluationPauseSeconds = 5f;
            cfg.dayPhaseRatio = 0.50f;
            cfg.duskPhaseRatio = 0.23f;
            cfg.nightPhaseRatio = 0.27f;
            cfg.quotaMultipliersByPlayers = new[] { 0.60f, 0.80f, 1.00f, 1.00f, 1.15f, 1.30f };
            cfg.threatCountMultipliersByPlayers = new[] { 0.65f, 0.85f, 1.00f, 1.10f, 1.25f, 1.40f };
            cfg.rewardMultipliersByPlayers = new[] { 1.15f, 1.05f, 1.00f, 1.00f, 1.08f, 1.15f };
            cfg.baseShiftCompletionBonus = 60;
            cfg.bonusPerShiftStep = 35;
            cfg.failureBonusDeductionFraction = 0.25f;
            cfg.firstCatchRookieBiteRange = new Vector2(8f, 15f);
            cfg.funnyReprimandTitles = new[]
            {
                "Штраф-выговор от Гендира (-25% премии)",
                "Выговор с занесением в мокрое дело (-25% премии)",
                "Лишение талонов на кипяток и доширак (-25% премии)",
                "Понижение до младшего черпальщика (-25% премии)",
                "Внеплановая инвентаризация сапог (-25% премии)"
            };
            EditorUtility.SetDirty(cfg);
        }

        private static void ConfigureBoatConfig(BoatConfigSO cfg)
        {
            cfg.hullMassKg = 220f;
            cfg.centerOfMassOffset = new Vector3(0f, -0.55f, 0f);
            cfg.buoyancyForcePerPoint = 1180f;
            cfg.maxSubmersionDepth = 1.25f;
            cfg.waterLinearDrag = 1.35f;
            cfg.waterAngularDrag = 2.6f;
            cfg.motorForwardForce = 1950f;
            cfg.motorReverseForce = 980f;
            cfg.motorMaxSpeed = 9.0f;
            cfg.rudderTorque = 540f;
            cfg.stallImpactSpeed = 5.2f;
            cfg.starterPullsRequired = 3;
            cfg.oarForwardImpulse = 265f;
            cfg.oarYawTorqueImpulse = 135f;
            cfg.oarStrokeCooldown = 0.55f;
            cfg.estimatedPlayerMassKg = 75f;
            cfg.maxComfortablePassengers = 4;
            cfg.baseMaxCargoKg = 260f;
            cfg.upgradedMaxCargoKg = 440f;
            cfg.deckWeightTorqueMultiplier = 1.12f;
            cfg.baseCapsizeRollDegrees = 55f;
            cfg.upgradedCapsizeRollDegrees = 72f;
            cfg.capsizeHoldSeconds = 0.55f;
            cfg.capsizeEjectImpulse = 5.5f;
            cfg.rightingRequiredSeconds = 2.6f;
            cfg.rightingMaxDistance = 4.5f;
            cfg.capsizeRecoveryPrompt = "[E] Перевернуть лодку «Казанка-М»";
            EditorUtility.SetDirty(cfg);
        }

        private static void ConfigureThreatConfig(ThreatConfigSO cfg)
        {
            cfg.globalEncounterCooldownSeconds = 35f;
            cfg.telegraphAudioVolume = 0.9f;
            EditorUtility.SetDirty(cfg);
        }

        #endregion

        #region 20 Fish Species

        private static List<FishDataSO> Generate20FishSpecies()
        {
            FishSpec[] specs =
            {
                // 1–8: Everyday & Mid-tier Swamp Office Fish
                new FishSpec
                {
                    FileName = "Fish_01_crucian_intern.asset", Id = "fish_01_crucian", DisplayName = "Карась-стажёр",
                    Description = "Грустно вздыхает на крючке и спрашивает, оплачивается ли переработка.",
                    WeightCategory = FishWeightCategory.Light, Rarity = FishRarity.Common, FightPattern = FishFightPattern.Steady,
                    MassKg = 1.8f, WeightRangeKg = new Vector2(1.1f, 2.8f), PriceRubles = 20,
                    PullResistance = 12f, FishStamina = 26f, ThrashFrequency = 0.25f,
                    BiteTimeSec = new Vector2(5f, 11f), ReelTimeSec = new Vector2(5f, 8f),
                    Zones = new[] { FishingZoneId.Pier, FishingZoneId.ReedShallows }, TimeMask = TimeOfDayFlags.All,
                    UniqueEffect = FishUniqueEffect.None, SinksInWater = false, IsFunnyTrash = false, PrefabName = "Fish_CatfishLawyer.prefab"
                },
                new FishSpec
                {
                    FileName = "Fish_02_perch_courier.asset", Id = "fish_02_perch", DisplayName = "Окунь-курьер",
                    Description = "Носится по мелководью с жёлтым рюкзаком и всегда опаздывает на 5 минут.",
                    WeightCategory = FishWeightCategory.Light, Rarity = FishRarity.Common, FightPattern = FishFightPattern.Dasher,
                    MassKg = 3.2f, WeightRangeKg = new Vector2(2.0f, 4.6f), PriceRubles = 30,
                    PullResistance = 17f, FishStamina = 32f, ThrashFrequency = 0.45f,
                    BiteTimeSec = new Vector2(6f, 12f), ReelTimeSec = new Vector2(6f, 10f),
                    Zones = new[] { FishingZoneId.Pier, FishingZoneId.ReedShallows }, TimeMask = TimeOfDayFlags.Day | TimeOfDayFlags.Dusk,
                    UniqueEffect = FishUniqueEffect.None, SinksInWater = false, IsFunnyTrash = false, PrefabName = "Fish_CatfishLawyer.prefab"
                },
                new FishSpec
                {
                    FileName = "Fish_03_bream_accountant.asset", Id = "fish_03_bream_accountant", DisplayName = "Лещ-бухгалтер",
                    Description = "При взвешивании требует оригинал накладной с синей печатью.",
                    WeightCategory = FishWeightCategory.Light, Rarity = FishRarity.Common, FightPattern = FishFightPattern.Steady,
                    MassKg = 4.5f, WeightRangeKg = new Vector2(3.0f, 6.2f), PriceRubles = 38,
                    PullResistance = 19f, FishStamina = 36f, ThrashFrequency = 0.30f,
                    BiteTimeSec = new Vector2(7f, 14f), ReelTimeSec = new Vector2(7f, 11f),
                    Zones = new[] { FishingZoneId.Pier, FishingZoneId.ReedShallows, FishingZoneId.AccountingBarge }, TimeMask = TimeOfDayFlags.All,
                    UniqueEffect = FishUniqueEffect.None, SinksInWater = false, IsFunnyTrash = false, PrefabName = "Fish_CatfishLawyer.prefab"
                },
                new FishSpec
                {
                    FileName = "Fish_04_pike_collector.asset", Id = "fish_04_pike_collector", DisplayName = "Щука-коллектор",
                    Description = "Хватает блесну без предупреждения и напоминает о просроченной квоте.",
                    WeightCategory = FishWeightCategory.Medium, Rarity = FishRarity.Uncommon, FightPattern = FishFightPattern.Dasher,
                    MassKg = 14f, WeightRangeKg = new Vector2(9.5f, 19.0f), PriceRubles = 75,
                    PullResistance = 32f, FishStamina = 54f, ThrashFrequency = 0.55f,
                    BiteTimeSec = new Vector2(8f, 16f), ReelTimeSec = new Vector2(10f, 15f),
                    Zones = new[] { FishingZoneId.ReedShallows, FishingZoneId.FloodedGarages }, TimeMask = TimeOfDayFlags.All,
                    UniqueEffect = FishUniqueEffect.None, SinksInWater = false, IsFunnyTrash = false, PrefabName = "Fish_CatfishLawyer.prefab"
                },
                new FishSpec
                {
                    FileName = "Fish_05_carp_sysadmin.asset", Id = "fish_05_carp_sysadmin", DisplayName = "Карп-сисадмин",
                    Description = "Живёт в затопленной серверной. На любые вопросы советует перезагрузить удочку.",
                    WeightCategory = FishWeightCategory.Medium, Rarity = FishRarity.Uncommon, FightPattern = FishFightPattern.Diver,
                    MassKg = 18f, WeightRangeKg = new Vector2(13f, 24f), PriceRubles = 85,
                    PullResistance = 34f, FishStamina = 60f, ThrashFrequency = 0.40f,
                    BiteTimeSec = new Vector2(9f, 17f), ReelTimeSec = new Vector2(11f, 16f),
                    Zones = new[] { FishingZoneId.FloodedGarages }, TimeMask = TimeOfDayFlags.All,
                    UniqueEffect = FishUniqueEffect.None, SinksInWater = false, IsFunnyTrash = false, PrefabName = "Fish_CatfishLawyer.prefab"
                },
                new FishSpec
                {
                    FileName = "Fish_06_ruffe_guard.asset", Id = "fish_06_ruffe_guard", DisplayName = "Ёрш-охранник",
                    Description = "Маленький, колючий, но разгадывает сканворды прямо на дне болота.",
                    WeightCategory = FishWeightCategory.Light, Rarity = FishRarity.Common, FightPattern = FishFightPattern.ZigZag,
                    MassKg = 2.6f, WeightRangeKg = new Vector2(1.5f, 3.8f), PriceRubles = 28,
                    PullResistance = 18f, FishStamina = 30f, ThrashFrequency = 0.55f,
                    BiteTimeSec = new Vector2(5f, 12f), ReelTimeSec = new Vector2(6f, 9f),
                    Zones = new[] { FishingZoneId.Pier, FishingZoneId.FloodedGarages }, TimeMask = TimeOfDayFlags.All,
                    UniqueEffect = FishUniqueEffect.None, SinksInWater = false, IsFunnyTrash = false, PrefabName = "Fish_CatfishLawyer.prefab"
                },
                new FishSpec
                {
                    FileName = "Fish_07_zander_manager.asset", Id = "fish_07_zander_manager", DisplayName = "Судак-менеджер",
                    Description = "Организует внезапный созвон в воде и уходит вправо по графику KPI.",
                    WeightCategory = FishWeightCategory.Medium, Rarity = FishRarity.Uncommon, FightPattern = FishFightPattern.Dasher,
                    MassKg = 15.5f, WeightRangeKg = new Vector2(11f, 21f), PriceRubles = 82,
                    PullResistance = 35f, FishStamina = 56f, ThrashFrequency = 0.50f,
                    BiteTimeSec = new Vector2(8f, 16f), ReelTimeSec = new Vector2(10f, 15f),
                    Zones = new[] { FishingZoneId.ReedShallows, FishingZoneId.AccountingBarge }, TimeMask = TimeOfDayFlags.Day | TimeOfDayFlags.Dusk,
                    UniqueEffect = FishUniqueEffect.None, SinksInWater = false, IsFunnyTrash = false, PrefabName = "Fish_CatfishLawyer.prefab"
                },
                new FishSpec
                {
                    FileName = "Fish_08_burbot_watchman.asset", Id = "fish_08_burbot_watchman", DisplayName = "Налим-вахтёр",
                    Description = "Выходит только в сумерках и проверяет пропуск на вылов донной рыбы.",
                    WeightCategory = FishWeightCategory.Medium, Rarity = FishRarity.Uncommon, FightPattern = FishFightPattern.Diver,
                    MassKg = 21f, WeightRangeKg = new Vector2(15f, 28f), PriceRubles = 96,
                    PullResistance = 38f, FishStamina = 64f, ThrashFrequency = 0.42f,
                    BiteTimeSec = new Vector2(9f, 18f), ReelTimeSec = new Vector2(12f, 17f),
                    Zones = new[] { FishingZoneId.FloodedGarages, FishingZoneId.AccountingBarge }, TimeMask = TimeOfDayFlags.Dusk | TimeOfDayFlags.Night,
                    UniqueEffect = FishUniqueEffect.None, SinksInWater = false, IsFunnyTrash = false, PrefabName = "Fish_CatfishLawyer.prefab"
                },

                // 9–12: Funny Swamp Trash (Comedic Relief!)
                new FishSpec
                {
                    FileName = "Fish_09_trash_boot.asset", Id = "fish_09_trash_boot", DisplayName = "Сапог главбуха [мусор]",
                    Description = "45-й размер, левый. Внутри записка: «Аванса не будет». Тонет камнем.",
                    WeightCategory = FishWeightCategory.Light, Rarity = FishRarity.Common, FightPattern = FishFightPattern.Steady,
                    MassKg = 5.5f, WeightRangeKg = new Vector2(4.0f, 7.0f), PriceRubles = 12,
                    PullResistance = 16f, FishStamina = 22f, ThrashFrequency = 0.15f,
                    BiteTimeSec = new Vector2(5f, 10f), ReelTimeSec = new Vector2(5f, 8f),
                    Zones = new[] { FishingZoneId.Pier, FishingZoneId.ReedShallows }, TimeMask = TimeOfDayFlags.All,
                    UniqueEffect = FishUniqueEffect.None, SinksInWater = true, IsFunnyTrash = true, PrefabName = "Prop_RoosterBox.prefab"
                },
                new FishSpec
                {
                    FileName = "Fish_10_trash_printer.asset", Id = "fish_10_trash_printer", DisplayName = "Принтер Canon 2003 [мусор]",
                    Description = "До сих пор мигает лампочкой «Замятие бумаги». Зинаида примет на запчасти!",
                    WeightCategory = FishWeightCategory.Medium, Rarity = FishRarity.Uncommon, FightPattern = FishFightPattern.Diver,
                    MassKg = 24f, WeightRangeKg = new Vector2(20f, 28f), PriceRubles = 55,
                    PullResistance = 30f, FishStamina = 42f, ThrashFrequency = 0.20f,
                    BiteTimeSec = new Vector2(7f, 14f), ReelTimeSec = new Vector2(9f, 14f),
                    Zones = new[] { FishingZoneId.FloodedGarages, FishingZoneId.AccountingBarge }, TimeMask = TimeOfDayFlags.All,
                    UniqueEffect = FishUniqueEffect.None, SinksInWater = true, IsFunnyTrash = true, PrefabName = "Fish_Fridge.prefab"
                },
                new FishSpec
                {
                    FileName = "Fish_11_trash_pass.asset", Id = "fish_11_trash_pass", DisplayName = "Просроченный пропуск [мусор]",
                    Description = "Пропуск №0042 от 1998 года. Фотография размыта, но печать ЗАО всё ещё видна.",
                    WeightCategory = FishWeightCategory.Light, Rarity = FishRarity.Common, FightPattern = FishFightPattern.Steady,
                    MassKg = 0.8f, WeightRangeKg = new Vector2(0.5f, 1.2f), PriceRubles = 18,
                    PullResistance = 10f, FishStamina = 18f, ThrashFrequency = 0.20f,
                    BiteTimeSec = new Vector2(5f, 10f), ReelTimeSec = new Vector2(5f, 7f),
                    Zones = new[] { FishingZoneId.Pier, FishingZoneId.AccountingBarge }, TimeMask = TimeOfDayFlags.All,
                    UniqueEffect = FishUniqueEffect.None, SinksInWater = false, IsFunnyTrash = true, PrefabName = "Prop_RoosterBox.prefab"
                },
                new FishSpec
                {
                    FileName = "Fish_12_trash_kettle.asset", Id = "fish_12_trash_kettle", DisplayName = "Чайник из переговорки [мусор]",
                    Description = "Сломана кнопка, внутри накипь эпохи перестройки. Булькает при переноске.",
                    WeightCategory = FishWeightCategory.Light, Rarity = FishRarity.Common, FightPattern = FishFightPattern.ZigZag,
                    MassKg = 3.6f, WeightRangeKg = new Vector2(2.8f, 4.5f), PriceRubles = 24,
                    PullResistance = 15f, FishStamina = 25f, ThrashFrequency = 0.35f,
                    BiteTimeSec = new Vector2(6f, 12f), ReelTimeSec = new Vector2(6f, 9f),
                    Zones = new[] { FishingZoneId.Pier, FishingZoneId.FloodedGarages }, TimeMask = TimeOfDayFlags.All,
                    UniqueEffect = FishUniqueEffect.None, SinksInWater = true, IsFunnyTrash = true, PrefabName = "Prop_RoosterBox.prefab"
                },

                // 13–19: Rare, Electric, Heavy Co-op & Legendary Anomalies (preserving all hero prefabs!)
                new FishSpec
                {
                    FileName = "Fish_13_eel_wire.asset", Id = "fish_13_eel_wire", DisplayName = "Угорь-провод",
                    Description = "Живой удлинитель на 220В. Бьёт импульсами по леске и искрит в мокрой лодке!",
                    WeightCategory = FishWeightCategory.Medium, Rarity = FishRarity.Uncommon, FightPattern = FishFightPattern.ElectricPulse,
                    MassKg = 12.5f, WeightRangeKg = new Vector2(9f, 16f), PriceRubles = 90,
                    PullResistance = 34f, FishStamina = 56f, ThrashFrequency = 0.55f,
                    BiteTimeSec = new Vector2(8f, 16f), ReelTimeSec = new Vector2(11f, 16f),
                    Zones = new[] { FishingZoneId.ReedShallows, FishingZoneId.FloodedGarages }, TimeMask = TimeOfDayFlags.Dusk | TimeOfDayFlags.Night,
                    UniqueEffect = FishUniqueEffect.ElectricShock, SinksInWater = false, IsFunnyTrash = false, PrefabName = "Fish_EelWire.prefab"
                },
                new FishSpec
                {
                    FileName = "Fish_14_rooster_box.asset", Id = "fish_14_rooster_box", DisplayName = "Коробка «ПЕТУХИ НА ПЛЕМЯ»",
                    Description = "Легендарная пасхалка Эльдара. Кукарекает на весь Затон и привлекает хищников!",
                    WeightCategory = FishWeightCategory.Medium, Rarity = FishRarity.Anomaly, FightPattern = FishFightPattern.ZigZag,
                    MassKg = 22f, WeightRangeKg = new Vector2(19f, 26f), PriceRubles = 185,
                    PullResistance = 28f, FishStamina = 48f, ThrashFrequency = 0.60f,
                    BiteTimeSec = new Vector2(10f, 18f), ReelTimeSec = new Vector2(10f, 16f),
                    Zones = new[] { FishingZoneId.Pier, FishingZoneId.ReedShallows }, TimeMask = TimeOfDayFlags.All,
                    UniqueEffect = FishUniqueEffect.RoosterEasterEgg, SinksInWater = false, IsFunnyTrash = false, PrefabName = "Prop_RoosterBox.prefab"
                },
                new FishSpec
                {
                    FileName = "Fish_15_squid_tax.asset", Id = "fish_15_squid_tax", DisplayName = "Кальмар-налоговик",
                    Description = "Выпускает чернильный акт сверки и списывает НДС прямо по дороге к весам.",
                    WeightCategory = FishWeightCategory.HeavyTwoPerson, Rarity = FishRarity.Rare, FightPattern = FishFightPattern.HeavyCoop,
                    MassKg = 54f, WeightRangeKg = new Vector2(44f, 65f), PriceRubles = 195,
                    PullResistance = 52f, FishStamina = 76f, ThrashFrequency = 0.48f,
                    BiteTimeSec = new Vector2(11f, 19f), ReelTimeSec = new Vector2(15f, 21f),
                    Zones = new[] { FishingZoneId.AccountingBarge }, TimeMask = TimeOfDayFlags.Dusk | TimeOfDayFlags.Night,
                    UniqueEffect = FishUniqueEffect.TaxDrain, SinksInWater = false, IsFunnyTrash = false, PrefabName = "Fish_SquidTax.prefab"
                },
                new FishSpec
                {
                    FileName = "Fish_16_catfish_lawyer.asset", Id = "fish_16_catfish_lawyer", DisplayName = "Сом в пиджаке",
                    Description = "Старший юрист ЗАО. Тащит рыбака к краю пирса и требует подпись на обходном.",
                    WeightCategory = FishWeightCategory.HeavyTwoPerson, Rarity = FishRarity.Rare, FightPattern = FishFightPattern.HeavyCoop,
                    MassKg = 68f, WeightRangeKg = new Vector2(56f, 82f), PriceRubles = 225,
                    PullResistance = 58f, FishStamina = 84f, ThrashFrequency = 0.50f,
                    BiteTimeSec = new Vector2(11f, 19f), ReelTimeSec = new Vector2(16f, 22f),
                    Zones = new[] { FishingZoneId.AccountingBarge, FishingZoneId.DeepPit }, TimeMask = TimeOfDayFlags.Dusk | TimeOfDayFlags.Night,
                    UniqueEffect = FishUniqueEffect.None, SinksInWater = false, IsFunnyTrash = false, PrefabName = "Fish_CatfishLawyer.prefab"
                },
                new FishSpec
                {
                    FileName = "Fish_17_fridge_fish.asset", Id = "fish_17_fridge_fish", DisplayName = "Рыба-холодильник",
                    Description = "Гудит компрессором «Бирюса», хлопает дверцей и кренит «Казанку-М» на борт!",
                    WeightCategory = FishWeightCategory.HeavyTwoPerson, Rarity = FishRarity.Anomaly, FightPattern = FishFightPattern.HeavyCoop,
                    MassKg = 112f, WeightRangeKg = new Vector2(98f, 128f), PriceRubles = 310,
                    PullResistance = 70f, FishStamina = 94f, ThrashFrequency = 0.45f,
                    BiteTimeSec = new Vector2(12f, 20f), ReelTimeSec = new Vector2(18f, 24f),
                    Zones = new[] { FishingZoneId.FloodedGarages, FishingZoneId.DeepPit }, TimeMask = TimeOfDayFlags.Dusk | TimeOfDayFlags.Night,
                    UniqueEffect = FishUniqueEffect.AcidHull, SinksInWater = true, IsFunnyTrash = false, PrefabName = "Fish_Fridge.prefab"
                },
                new FishSpec
                {
                    FileName = "Fish_18_sturgeon_director.asset", Id = "fish_18_sturgeon_director", DisplayName = "Осётр-директор",
                    Description = "Четырёхметровый начальник отдела глубин. Вытягивается только бригадной Репкой!",
                    WeightCategory = FishWeightCategory.HeavyTwoPerson, Rarity = FishRarity.Anomaly, FightPattern = FishFightPattern.HeavyCoop,
                    MassKg = 158f, WeightRangeKg = new Vector2(138f, 180f), PriceRubles = 410,
                    PullResistance = 82f, FishStamina = 108f, ThrashFrequency = 0.52f,
                    BiteTimeSec = new Vector2(13f, 20f), ReelTimeSec = new Vector2(19f, 25f),
                    Zones = new[] { FishingZoneId.DeepPit }, TimeMask = TimeOfDayFlags.Night,
                    UniqueEffect = FishUniqueEffect.AcidHull, SinksInWater = false, IsFunnyTrash = false, PrefabName = "Fish_CatfishLawyer.prefab"
                },
                new FishSpec
                {
                    FileName = "Fish_19_golden_kickback.asset", Id = "fish_19_golden_kickback", DisplayName = "Золотой карась-откат",
                    Description = "Мифический блестящий карась. Исполняет три желания, но все три облагаются налогом.",
                    WeightCategory = FishWeightCategory.Medium, Rarity = FishRarity.Anomaly, FightPattern = FishFightPattern.Dasher,
                    MassKg = 16f, WeightRangeKg = new Vector2(12f, 20f), PriceRubles = 350,
                    PullResistance = 48f, FishStamina = 74f, ThrashFrequency = 0.65f,
                    BiteTimeSec = new Vector2(12f, 20f), ReelTimeSec = new Vector2(14f, 20f),
                    Zones = new[] { FishingZoneId.AccountingBarge, FishingZoneId.DeepPit }, TimeMask = TimeOfDayFlags.Dusk | TimeOfDayFlags.Night,
                    UniqueEffect = FishUniqueEffect.None, SinksInWater = false, IsFunnyTrash = false, PrefabName = "Fish_CatfishLawyer.prefab"
                },

                // 20: Shift 5 Boss Trophy
                new FishSpec
                {
                    FileName = "Fish_20_boss_gendir.asset", Id = "fish_20_boss_gendir", DisplayName = "Гендир-01 (Трофей)",
                    Description = "Генеральный директор «Гнилого Затона» (320 кг). Сдайте на весы для ЛИКВИДАЦИИ ЮРЛИЦА!",
                    WeightCategory = FishWeightCategory.GiantBoss, Rarity = FishRarity.Boss, FightPattern = FishFightPattern.HeavyCoop,
                    MassKg = 320f, WeightRangeKg = new Vector2(300f, 345f), PriceRubles = 1500,
                    PullResistance = 115f, FishStamina = 145f, ThrashFrequency = 0.58f,
                    BiteTimeSec = new Vector2(12f, 20f), ReelTimeSec = new Vector2(20f, 25f),
                    Zones = new[] { FishingZoneId.DeepPit }, TimeMask = TimeOfDayFlags.All,
                    UniqueEffect = FishUniqueEffect.TaxDrain, SinksInWater = false, IsFunnyTrash = false, PrefabName = "Boss_Gendir01.prefab"
                }
            };

            List<FishDataSO> result = new List<FishDataSO>(specs.Length);
            for (int i = 0; i < specs.Length; i++)
            {
                FishSpec s = specs[i];
                FishDataSO asset = CreateOrLoadAsset<FishDataSO>($"{FishDir}/{s.FileName}");
                asset.id = s.Id;
                asset.displayName = s.DisplayName;
                asset.encyclopediaDescription = s.Description;
                asset.weightCategory = s.WeightCategory;
                asset.rarity = s.Rarity;
                asset.fightPattern = s.FightPattern;
                asset.massKg = s.MassKg;
                asset.weightRangeKg = s.WeightRangeKg;
                asset.basePriceRubles = s.PriceRubles;
                asset.pullResistance = s.PullResistance;
                asset.fishStamina = s.FishStamina;
                asset.thrashFrequency = s.ThrashFrequency;
                asset.biteTimeRangeSeconds = s.BiteTimeSec;
                asset.targetReelTimeSeconds = s.ReelTimeSec;
                asset.habitatZones = s.Zones;
                asset.activeTimeMask = s.TimeMask;
                asset.uniqueEffect = s.UniqueEffect;
                asset.sinksInWater = s.SinksInWater;
                asset.isFunnyTrash = s.IsFunnyTrash;

                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabRoot}/{s.PrefabName}");
                if (prefab != null)
                {
                    asset.worldPrefab = prefab;
                }

                EditorUtility.SetDirty(asset);
                result.Add(asset);
            }

            return result;
        }

        #endregion

        #region 10 Meaningful Shop Upgrades

        private static List<ShopItemSO> Generate10ShopUpgrades()
        {
            ShopSpec[] specs =
            {
                new ShopSpec
                {
                    FileName = "Shop_01_titanium_line.asset", Id = "shop_01_titanium_line",
                    Category = ShopItemCategory.Rod, DisplayName = "Титановая леска",
                    Description = "Прочность лески +60%: выдерживает рывки Сома в пиджаке и Холодильника без обрыва.",
                    PriceRubles = 140, RequiredShift = 1, IsConsumable = false, WeightKg = 0.5f,
                    PrimaryBonus = 1.60f, SecondaryBonus = 0.15f, BonusTag = "rod_strength"
                },
                new ShopSpec
                {
                    FileName = "Shop_02_motor_vikhr30.asset", Id = "shop_02_motor_vikhr30",
                    Category = ShopItemCategory.BoatUpgrade, DisplayName = "Мотор Вихрь-30",
                    Description = "Легендарный советский лодочный мотор (+55% тяги): добирайтесь до Баржи и Ямы за секунды!",
                    PriceRubles = 220, RequiredShift = 1, IsConsumable = false, WeightKg = 28f,
                    PrimaryBonus = 1.55f, SecondaryBonus = 1.25f, BonusTag = "boat_motor"
                },
                new ShopSpec
                {
                    FileName = "Shop_03_igor_echolot.asset", Id = "shop_03_igor_echolot",
                    Category = ShopItemCategory.Gear, DisplayName = "Эхолот Игоря",
                    Description = "Подсвечивает косяки редких рыб и глубину в радиусе 45 м. Игорь клянётся, что не фонит.",
                    PriceRubles = 180, RequiredShift = 2, IsConsumable = false, WeightKg = 1.8f,
                    PrimaryBonus = 45f, SecondaryBonus = 1.25f, BonusTag = "echolot"
                },
                new ShopSpec
                {
                    FileName = "Shop_04_rooster_bait.asset", Id = "shop_04_rooster_bait",
                    Category = ShopItemCategory.Bait, DisplayName = "Коробка племенных петухов",
                    Description = "Ускоряет поклёвку ×1.6 и приманивает аномальные трофеи! Осторожно: шум привлекает угроз.",
                    PriceRubles = 160, RequiredShift = 2, IsConsumable = true, WeightKg = 4.5f,
                    PrimaryBonus = 1.0f, SecondaryBonus = 1.60f, BonusTag = "rooster_bait"
                },
                new ShopSpec
                {
                    FileName = "Shop_05_swamp_boots.asset", Id = "shop_05_swamp_boots",
                    Category = ShopItemCategory.Gear, DisplayName = "Сапоги-болотники",
                    Description = "Тяжёлая подошва снижает стаскивание при вываживании гигантов на 60% и ускоряет шаг в воде.",
                    PriceRubles = 150, RequiredShift = 1, IsConsumable = false, WeightKg = 3.2f,
                    PrimaryBonus = 0.60f, SecondaryBonus = 1.20f, BonusTag = "swamp_boots"
                },
                new ShopSpec
                {
                    FileName = "Shop_06_fast_defib.asset", Id = "shop_06_fast_defib",
                    Category = ShopItemCategory.Gear, DisplayName = "Шустрый дефибриллятор",
                    Description = "Мгновенно поднимает павшего коллегу с 75 HP и оглушает ближайшую угрозу на 4 секунды!",
                    PriceRubles = 200, RequiredShift = 2, IsConsumable = false, WeightKg = 3.5f,
                    PrimaryBonus = 75f, SecondaryBonus = 4.0f, BonusTag = "defib"
                },
                new ShopSpec
                {
                    FileName = "Shop_07_searchlight.asset", Id = "shop_07_searchlight",
                    Category = ShopItemCategory.BoatUpgrade, DisplayName = "Фонарь-прожектор",
                    Description = "Устанавливает мощный прожектор на нос «Казанки-М»: пробивает ночной туман и слепит Рыбнадзора.",
                    PriceRubles = 170, RequiredShift = 2, IsConsumable = false, WeightKg = 6.0f,
                    PrimaryBonus = 40f, SecondaryBonus = 5.0f, BonusTag = "boat_spotlight"
                },
                new ShopSpec
                {
                    FileName = "Shop_08_cashier_vest.asset", Id = "shop_08_cashier_vest",
                    Category = ShopItemCategory.Gear, DisplayName = "Бронежилет кассира",
                    Description = "+45 макс. HP и резиновая подкладка от первого разряда Угря-провода. Выдан под роспись.",
                    PriceRubles = 260, RequiredShift = 3, IsConsumable = false, WeightKg = 5.5f,
                    PrimaryBonus = 45f, SecondaryBonus = 1.0f, BonusTag = "cashier_vest"
                },
                new ShopSpec
                {
                    FileName = "Shop_09_harpoon_hook.asset", Id = "shop_09_harpoon_hook",
                    Category = ShopItemCategory.Rod, DisplayName = "Крючок-гарпун",
                    Description = "Прочность ×2.1 и скорость вытягивания +35%: создан специально для Осётр-директора и Гендира-01!",
                    PriceRubles = 340, RequiredShift = 3, IsConsumable = false, WeightKg = 2.4f,
                    PrimaryBonus = 2.10f, SecondaryBonus = 1.35f, BonusTag = "harpoon_hook"
                },
                new ShopSpec
                {
                    FileName = "Shop_10_doshirak_thermos.asset", Id = "shop_10_doshirak_thermos",
                    Category = ShopItemCategory.Gear, DisplayName = "Термос с дошираком",
                    Description = "Горячий бульон восстанавливает 60 HP, 100% стамины и даёт +25% бодрости на 45 секунд!",
                    PriceRubles = 95, RequiredShift = 1, IsConsumable = true, WeightKg = 1.2f,
                    PrimaryBonus = 60f, SecondaryBonus = 45f, BonusTag = "thermos"
                }
            };

            List<ShopItemSO> result = new List<ShopItemSO>(specs.Length);
            for (int i = 0; i < specs.Length; i++)
            {
                ShopSpec s = specs[i];
                ShopItemSO item = CreateOrLoadAsset<ShopItemSO>($"{ShopDir}/{s.FileName}");
                item.id = s.Id;
                item.category = s.Category;
                item.displayName = s.DisplayName;
                item.funnyDescription = s.Description;
                item.priceRubles = s.PriceRubles;
                item.requiredShift = s.RequiredShift;
                item.isConsumable = s.IsConsumable;
                item.weightKg = s.WeightKg;
                item.primaryBonusValue = s.PrimaryBonus;
                item.secondaryBonusValue = s.SecondaryBonus;
                item.bonusTag = s.BonusTag;

                EditorUtility.SetDirty(item);
                result.Add(item);
            }

            return result;
        }

        #endregion

        #region Shifts, Prefabs & Scene Wiring

        private static List<ShiftConfigSO> UpdateShiftConfigs(EconomyConfigSO economy)
        {
            string[] titles =
            {
                "Смена 1: Испытательный срок",
                "Смена 2: Квартальная инвентаризация",
                "Смена 3: Ночная проверка Рыбнадзора",
                "Смена 4: Предбанкротный аврал",
                "Смена 5: ЛИКВИДАЦИЯ ГЕНДИРА-01"
            };

            List<ShiftConfigSO> list = new List<ShiftConfigSO>(5);
            for (int i = 0; i < 5; i++)
            {
                int shiftNum = i + 1;
                ShiftConfigSO shift = CreateOrLoadAsset<ShiftConfigSO>($"{ShiftsDir}/Shift_{shiftNum:00}.asset");
                shift.shiftNumber = shiftNum;
                shift.shiftTitle = titles[i];
                shift.isBossShift = shiftNum == 5;
                shift.baseQuotaRubles = economy.GetBaseQuotaForShift(shiftNum);
                shift.durationSeconds = economy.shiftDurationSeconds;
                EditorUtility.SetDirty(shift);
                list.Add(shift);
            }

            return list;
        }

        private static void WirePrefabs(BoatConfigSO boatConfig, ThreatConfigSO threatConfig)
        {
            // 1. Player_ZAO.prefab -> FunnySystemsController & GhostSpectatorController
            string playerPath = $"{PrefabRoot}/Player_ZAO.prefab";
            if (File.Exists(playerPath))
            {
                GameObject playerRoot = PrefabUtility.LoadPrefabContents(playerPath);
                try
                {
                    if (playerRoot.GetComponent<FunnySystemsController>() == null)
                    {
                        playerRoot.AddComponent<FunnySystemsController>();
                    }

                    if (playerRoot.GetComponent<GhostSpectatorController>() == null)
                    {
                        playerRoot.AddComponent<GhostSpectatorController>();
                    }

                    PrefabUtility.SaveAsPrefabAsset(playerRoot, playerPath);
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(playerRoot);
                }
            }

            // 2. Boat_Kazanka.prefab -> BoatConfigSO
            string boatPath = $"{PrefabRoot}/Boat_Kazanka.prefab";
            if (File.Exists(boatPath) && boatConfig != null)
            {
                GameObject boatRoot = PrefabUtility.LoadPrefabContents(boatPath);
                try
                {
                    BoatBuoyancyController buoyancy = boatRoot.GetComponent<BoatBuoyancyController>();
                    if (buoyancy != null)
                    {
                        AssignSerializedObjectReference(buoyancy, "boatConfig", boatConfig);
                    }

                    BoatHelmController helm = boatRoot.GetComponentInChildren<BoatHelmController>(includeInactive: true);
                    if (helm != null)
                    {
                        AssignSerializedObjectReference(helm, "boatConfig", boatConfig);
                    }

                    PrefabUtility.SaveAsPrefabAsset(boatRoot, boatPath);
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(boatRoot);
                }
            }

            // 3. Threat & Boss prefabs -> ThreatConfigSO + threatId
            (string prefab, string id)[] threatMappings =
            {
                ("Threat_FishInspector.prefab", "fish_inspector"),
                ("Threat_ReedWhisperer.prefab", "reed_whisperer"),
                ("Threat_AccountantLeech.prefab", "accountant_leech"),
                ("Threat_AbyssPuller.prefab", "abyss_puller"),
                ("Boss_Gendir01.prefab", "boss_gendir_01")
            };

            for (int i = 0; i < threatMappings.Length; i++)
            {
                string path = $"{PrefabRoot}/{threatMappings[i].prefab}";
                if (!File.Exists(path) || threatConfig == null)
                {
                    continue;
                }

                GameObject root = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    ThreatBaseAI ai = root.GetComponent<ThreatBaseAI>();
                    if (ai != null)
                    {
                        SerializedObject so = new SerializedObject(ai);
                        SerializedProperty cfgProp = so.FindProperty("threatConfig");
                        if (cfgProp != null) cfgProp.objectReferenceValue = threatConfig;
                        SerializedProperty idProp = so.FindProperty("threatId");
                        if (idProp != null) idProp.stringValue = threatMappings[i].id;
                        so.ApplyModifiedPropertiesWithoutUndo();
                    }

                    PrefabUtility.SaveAsPrefabAsset(root, path);
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(root);
                }
            }
        }

        private static void WireMainSceneIfExists(GameDatabaseSO database, EconomyConfigSO economyConfig)
        {
            if (!File.Exists(MainScenePath))
            {
                return;
            }

            Scene scene = EditorSceneManager.OpenScene(MainScenePath, OpenSceneMode.Single);

            ShiftCycleManager shiftMgr = UnityEngine.Object.FindFirstObjectByType<ShiftCycleManager>();
            if (shiftMgr != null)
            {
                AssignSerializedObjectReference(shiftMgr, "gameDatabase", database);
                AssignSerializedObjectReference(shiftMgr, "economyConfig", economyConfig);
                EditorUtility.SetDirty(shiftMgr);
            }

            DebugCheatMenuUI debugMenu = UnityEngine.Object.FindFirstObjectByType<DebugCheatMenuUI>();
            if (debugMenu == null)
            {
                GameObject debugObj = new GameObject("DebugCheatMenuUI_F1");
                debugMenu = debugObj.AddComponent<DebugCheatMenuUI>();
            }

            AssignSerializedObjectReference(debugMenu, "gameDatabase", database);
            AssignThreatPrefabsToDebugMenu(debugMenu);
            EditorUtility.SetDirty(debugMenu);

            EditorSceneManager.SaveScene(scene);
        }

        private static void AssignThreatPrefabsToDebugMenu(DebugCheatMenuUI debugMenu)
        {
            string[] names =
            {
                "Threat_FishInspector.prefab",
                "Threat_ReedWhisperer.prefab",
                "Threat_AccountantLeech.prefab",
                "Threat_AbyssPuller.prefab",
                "Boss_Gendir01.prefab"
            };

            List<GameObject> loaded = new List<GameObject>();
            for (int i = 0; i < names.Length; i++)
            {
                GameObject go = AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabRoot}/{names[i]}");
                if (go != null) loaded.Add(go);
            }

            SerializedObject so = new SerializedObject(debugMenu);
            SerializedProperty arr = so.FindProperty("threatPrefabs");
            if (arr != null && arr.isArray)
            {
                arr.arraySize = loaded.Count;
                for (int i = 0; i < loaded.Count; i++)
                {
                    arr.GetArrayElementAtIndex(i).objectReferenceValue = loaded[i];
                }
                so.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        private static void AssignSerializedObjectReference(UnityEngine.Object target, string propertyName, UnityEngine.Object value)
        {
            if (target == null || value == null)
            {
                return;
            }

            SerializedObject so = new SerializedObject(target);
            SerializedProperty prop = so.FindProperty(propertyName);
            if (prop != null)
            {
                prop.objectReferenceValue = value;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        private static T CreateOrLoadAsset<T>(string path) where T : ScriptableObject
        {
            T existing = AssetDatabase.LoadAssetAtPath<T>(path);
            if (existing != null)
            {
                return existing;
            }

            T instance = ScriptableObject.CreateInstance<T>();
            AssetDatabase.CreateAsset(instance, path);
            return instance;
        }

        private static void EnsureDirectories()
        {
            string[] dirs = { ConfigsDir, FishDir, ShopDir, ShiftsDir, SoRoot + "/Database" };
            for (int i = 0; i < dirs.Length; i++)
            {
                if (!Directory.Exists(dirs[i]))
                {
                    Directory.CreateDirectory(dirs[i]);
                }
            }
        }

        #endregion
    }
}
#endif
