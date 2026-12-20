# Технический дизайн-документ (TDD) — «ЗАО ПОСЛЕДНИЙ УЛОВ»

> **Версия документа:** 1.0  
> **Целевой движок:** Unity 6 LTS (`6000.0.x`)  
> **Рендер-пайплайн:** URP 3D (`Forward+`)  
> **Сетевой стек:** Netcode for GameObjects (NGO `2.x`) + Unity Relay + Unity Lobby + Vivox (3D Proximity Voice)  
> **Целевая платформа:** Windows x64 (PC, DirectX 11 / DirectX 12)  
> **Целевая производительность:** Стабильные **60 FPS в 1080p** на GTX 1650 (4 GB) / RTX 3050 Laptop (4 GB) / AMD RX 590 GME (8 GB)  
> **Игровой формат:** 3D онлайн-кооп от первого лица на 4–6 игроков (топология Host-Client)

---

## Содержание

1. [Архитектура проекта и структура папок Unity](#1-архитектура-проекта-и-структура-папок-unity)
2. [Список Unity-пакетов (UPM) и версий](#2-список-unity-пакетов-upm-и-версий)
3. [Сетевая архитектура и синхронизация систем](#3-сетевая-архитектура-и-синхронизация-систем)
4. [Архитектура данных (ScriptableObjects) и система сохранений](#4-архитектура-данных-scriptableobjects-и-система-сохранений)
5. [Бюджеты производительности и графические пресеты](#5-бюджеты-производительности-и-графические-пресеты)
6. [Пайплайн Blender → Unity](#6-пайплайн-blender--unity)
7. [Пайплайн сборки Windows (.exe) и тестирования мультиплеера](#7-пайплайн-сборки-windows-exe-и-тестирования-мультиплеера)

---

## 1. Архитектура проекта и структура папок Unity

### 1.1. Архитектурные принципы

Проект строится на модульной архитектуре с жёстким разделением ответственности на три слоя — **Domain (Логика и данные)**, **Network (Синхронизация NGO)** и **View (Визуал, анимация, аудио, UI)**. Использование God-объектов (вроде `GameManager` на 3000 строк) запрещено.

```mermaid
flowchart LR
    subgraph Data["Data Layer (ScriptableObjects)"]
        SO["FishDataSO / ThreatDataSO / ShopItemSO / ShiftConfigSO"]
        DB["GameDatabaseSO (Read-Only Registry)"]
    end

    subgraph Domain["Domain Layer (Pure C# / Simulation)"]
        Sim["FishingSimulation / EconomyRules / BuoyancyMath / NoiseModel"]
    end

    subgraph Network["Network Layer (NGO NetworkBehaviour)"]
        Net["NetworkSession / NetworkBoat / NetworkCarryable / NetworkPlayer"]
    end

    subgraph View["View Layer (MonoBehaviour / Shaders / Audio)"]
        Vis["FPCamera / RopeRenderer / RagdollView / VivoxBridge / HUD"]
    end

    SO --> DB
    DB --> Domain
    Domain <--> Network
    Network --> View
    View -- "Player Inputs (New Input System)" --> Network
```

**Ключевые правила:**
- **Никаких прямых ссылок из Domain в View:** симуляция (расчёт натяжения лески, расчёт плавучести, экономика смены, шум) пишется на чистом C# без зависимостей от UI и VFX, и общается через C#-события (`event Action<T>`).
- **Изоляция сборок (Assembly Definitions `.asmdef`):** каждый функциональный модуль оформлен в отдельную сборку, что ускоряет компиляцию в редакторе до 1–2 секунд и физически запрещает циклические зависимости.
- **Сервис-локатор / DI-контейнер на уровне сцены:** лёгкий `BootstrapInstaller` (без тяжёлого рефлексивного Zenject) инициализирует сервисы сессии (`RelayService`, `LobbyService`, `VivoxVoiceService`, `SaveService`, `InputService`) в `DontDestroyOnLoad` при старте игры.

### 1.2. Структура папок Unity (`Assets/_Project`)

Все проектные ассеты находятся строго внутри `Assets/_Project`, сторонние плагины — в `Assets/Plugins` или `Packages/`.

```text
Assets/
└── _Project/
    ├── Core/                           # Точка входа, шина событий, пулы, утилиты, сохранения
    │   ├── Bootstrap/                  # AppBootstrap.cs, ServiceRegistry.cs
    │   ├── SaveSystem/                 # SaveManager.cs, ProfileSaveData.cs, CampaignSaveData.cs
    │   ├── Settings/                   # GraphicsPresetManager.cs, AudioSettingsManager.cs
    │   ├── Input/                      # InputActions (.inputactions), InputRebindService.cs
    │   └── ZAO.Core.asmdef
    ├── Networking/                     # NGO, Relay, Lobby, Vivox, сетевые утилиты
    │   ├── Connection/                 # LobbyManager.cs, RelayConnector.cs, NetworkBootstrap.cs
    │   ├── Voice/                      # VivoxManager.cs, VivoxPositionalUpdater.cs, MicNoiseReporter.cs
    │   ├── Sync/                       # ClientNetworkTransform.cs, DeckRelativeTransform.cs
    │   └── ZAO.Networking.asmdef
    ├── Player/                         # Контроллер от 1-го лица, руки, инвентарь, здоровье, рэгдолл
    │   ├── Movement/                   # FPCharacterController.cs, BoatDeckGrounder.cs
    │   ├── Camera/                     # FPCameraController.cs, HeadBobView.cs
    │   ├── Interaction/                # InteractionRaycaster.cs, IInteractable.cs
    │   ├── Ragdoll/                    # NetworkRagdollController.cs, ActiveRagdollBlender.cs
    │   ├── Inventory/                  # BeltInventory.cs, EquippedItemView.cs
    │   └── ZAO.Player.asmdef
    ├── Fishing/                        # Удочки, заброс, физика лески, совместное вываживание
    │   ├── Domain/                     # ReelingMath.cs, FishFightFSM.cs
    │   ├── Network/                    # NetworkFishingSession.cs, NetworkHookedFish.cs
    │   ├── View/                       # RodBendView.cs, VerletFishingLine.cs, BobberView.cs
    │   └── ZAO.Fishing.asmdef
    ├── CarryPhysics/                   # Физическая переноска вдвоём и перетаскивание тел
    │   ├── Domain/                     # CarryConstraintSolver.cs
    │   ├── Network/                    # NetworkCarryableObject.cs, CarryJointAnchor.cs
    │   ├── View/                       # TwoHandIKDriver.cs, WeightStrainFeedback.cs
    │   └── ZAO.CarryPhysics.asmdef
    ├── Boat/                           # Лодка, плавучесть, штурвал, палуба, улучшения
    │   ├── Domain/                     # WaveHeightProvider.cs, BuoyancyFloaterMath.cs
    │   ├── Network/                    # NetworkBoatController.cs, BoatHelmStation.cs
    │   ├── View/                       # BoatWakeVFX.cs, BoatEngineAudio.cs
    │   └── ZAO.Boat.asmdef
    ├── Creatures/                      # Угрозы, ИИ-сенсоры (слух от Vivox, зрение), навигация
    │   ├── Sensors/                    # NoiseStimulusBus.cs, HearingSensor.cs, VisionSensor.cs
    │   ├── AI/                         # ThreatBrain.cs, ThreatStateMachine.cs
    │   ├── Network/                    # NetworkThreatEntity.cs
    │   └── ZAO.Creatures.asmdef
    ├── Economy/                        # Смены, квота, приёмка улова, магазин, энциклопедия
    │   ├── Shift/                      # ShiftCycleController.cs, QuotaEvaluator.cs
    │   ├── Shop/                       # ShopTerminalController.cs, DeliverySpawner.cs
    │   ├── Encyclopedia/               # EncyclopediaTracker.cs
    │   └── ZAO.Economy.asmdef
    ├── UI/                             # HUD, меню лобби, терминал магазина, настройки, ребинд
    │   ├── HUD/                        # TensionMeterUI.cs, StaminaUI.cs, InteractPromptUI.cs
    │   ├── Lobby/                      # MainMenuUI.cs, LobbyBrowserUI.cs, JoinCodeUI.cs
    │   ├── Terminal/                   # ShopUI.cs, EncyclopediaUI.cs
    │   ├── Settings/                   # GraphicsSettingsUI.cs, KeybindRowUI.cs
    │   └── ZAO.UI.asmdef
    ├── Audio/                          # AudioMixer, банки звуков, подводный DSP, эмбиент
    │   ├── Mixers/                     # MasterMixer.mixer
    │   ├── Clips/                      # SFX/, Ambient/, Boat/, Creatures/, UI/
    │   └── ZAO.Audio.asmdef
    ├── Art/                            # Импортированные ассеты из Blender
    │   ├── Characters/                 # Meshes/, Textures/, Materials/, Animations/
    │   ├── Fish/
    │   ├── Creatures/
    │   ├── Boat/
    │   ├── Environment/                # Pier/, Islands/, Props/
    │   └── VFX/                        # WaterSplash/, Fog/, Blood/, Sparks/
    ├── Shaders/                        # HLSL-инклуды и Shader Graph
    │   ├── Include/                    # WaterWaves.hlsl (общая математика с C#!)
    │   ├── Water/                      # SG_OceanWater.shadergraph
    │   ├── Environment/                # SG_WetSurface.shadergraph, SG_HeightFog.shadergraph
    │   └── Characters/                 # SG_CharacterLit.shadergraph
    ├── ScriptableObjects/              # Ассеты данных (конфиги)
    │   ├── Database/                   # GameDatabase.asset
    │   ├── Fish/                       # Fish_*.asset
    │   ├── Threats/                    # Threat_*.asset
    │   ├── ShopItems/                  # Item_*.asset
    │   ├── Shifts/                     # Shift_01.asset ...
    │   ├── Characters/                 # Char_*.asset
    │   └── Graphics/                   # URP_Low.asset, URP_Medium.asset, URP_High.asset
    ├── Scenes/                         # Boot.unity, MainMenu.unity, PierHub.unity, OpenSea.unity
    ├── Prefabs/                        # Сетевые и игровые префабы (NetworkPrefabsList)
    └── Editor/                         # Инструменты импорта и валидации ассетов (ArtImportPostprocessor.cs)
```

---

## 2. Список Unity-пакетов (UPM) и версий

Все зависимости фиксируются в `Packages/manifest.json` для целевой версии **Unity 6000.0.x LTS**.

| Пакет (UPM ID) | Рекомендуемая версия | Назначение в проекте |
| :--- | :--- | :--- |
| `com.unity.render-pipelines.universal` | `17.0.x` (встроен в Unity 6) | URP 3D (Forward+), Shader Graph, Post-Processing, Render Graph |
| `com.unity.netcode.gameobjects` | `2.2.x` | Основной сетевой фреймворк Host-Client (NGO 2.x, улучшенный NetworkTransform и RPC) |
| `com.unity.transport` | `2.4.x` (зависимость NGO) | UDP-транспорт с поддержкой Relay и встроенного симулятора лагов/потерь |
| `com.unity.multiplayer.tools` | `2.2.x` | Network Profiler, RNSM (Runtime Network Stats Monitor) для контроля трафика |
| `com.unity.multiplayer.playmode` | `1.3.x` / `1.4.x` | Локальный запуск 2–4 виртуальных клиентов прямо внутри одного Unity Editor |
| `com.unity.services.core` | `1.14.x` | Ядро Unity Gaming Services (UGS) |
| `com.unity.services.authentication` | `3.3.x` | Анонимная авторизация игроков для доступа к Lobby, Relay и Vivox |
| `com.unity.services.relay` | `1.1.x` | NAT traversal (проброс соединений без белого IP, подключение по Join Code) |
| `com.unity.services.lobby` | `1.2.x` | Поиск комнат, приватные лобби по коду, метаданные смены и слотов |
| `com.unity.services.vivox` | `16.5.x` | 3D Proximity Voice Chat (позиционный звук по трансформу головы + AudioEnergy) |
| `com.unity.inputsystem` | `1.11.x` | New Input System (клавиатура/мышь, геймпад, интерактивный ребинд клавиш) |
| `com.unity.cinemachine` | `3.1.x` | Камера от 1-го лица, процедурная тряска при поклёвке/волнах, плавные переходы (штурвал, смерть) |
| `com.unity.ugui` | `2.0.x` (включает TMP) | UI-система и TextMeshPro (в Unity 6 TMP объединён с `com.unity.ugui`) |
| `com.unity.ai.navigation` | `2.0.x` | NavMesh Surface для ИИ угроз на причале, островах и палубе |
| `com.unity.animation.rigging` | `1.3.x` | Лёгкий Two-Bone IK для фиксации рук на ручках переносимых объектов и удочке |
| `com.unity.collections` + `com.unity.mathematics` + `com.unity.burst` | `2.5.x` / `1.3.x` / `1.8.x` | Быстрый расчёт волн Герстнера (SIMD/Burst) без аллокаций GC |

> **Примечание по URP Forward+ vs Forward для GTX 1650 / RX 590 GME:**  
> Выбран **URP Forward+**. В ночных и туманных вылазках 4–6 игроков одновременно используют фонарики, палубные прожекторы, навигационные огни лодки и биолюминесцентных тварей. Классический Forward имеет жёсткий лимит 8 источников света на объект, что вызывает заметное «мигание» (light popping) на палубе. В Forward+ кластеризация света на compute-шейдере занимает **~0.35–0.55 мс** на GTX 1650 и RX 590 GME в 1080p, полностью убирая лимит на объект. Чтобы не просаживать GPU тенями, **дополнительные источники света по умолчанию НЕ отбрасывают тени** (максимум 0/1/2 теневых дополнительных источника в зависимости от пресета).

---

## 3. Сетевая архитектура и синхронизация систем

### 3.1. Базовые сетевые параметры и бюджет трафика

- **Топология:** Host-Client (один из игроков выступает Host = Server + Local Client), подключение через **Unity Relay** (поддержка 4–6 игроков).
- **Сетевой тикрейт (`NetworkManager.NetworkConfig.TickRate`):** **30 Hz** (33.3 мс). Оптимальный баланс между плавностью физики и нагрузкой на исходящий канал хоста.
- **Физический тикрейт (`Time.fixedDeltaTime`):** **50 Hz** (0.02 с) на Хосте.
- **Бюджет трафика:**
  - Входящий/исходящий на одного клиента: **≤ 45 KB/s** (пик до 65 KB/s при активной рыбалке + переноске).
  - Исходящий на Хосте (5 удалённых клиентов): **≤ 250–320 KB/s** (~2.5 Мбит/с), что стабильно работает на любом домашнем интернете.
- **Сетевые правила NGO 2.x:** использование `INetworkSerializable` со сжатием (квантование углов, `half`/`short`, битовые маски), запрет на передачу `string` в частых RPC (только `ushort` ID из `GameDatabaseSO`), `Unreliable` доставка для высокочастотных снимков состояния.

### 3.2. Матрица авторитетности (Host vs Client)

| Система | Авторитетность | Способ синхронизации | Частота | Причина выбора |
| :--- | :--- | :--- | :--- | :--- |
| **Движение игрока (1-е лицо)** | **Client-Authoritative** (с sanity-проверкой на Хосте) | `ClientNetworkTransform` / `DeckRelativeTransform` | 30 Hz (delta) | 0 мс инпут-лаг в коопе друзей, нет rubber-banding на лодке |
| **Поворот головы / фонарик** | **Client-Authoritative** | `NetworkVariable<uint>` (упакованные pitch/yaw) | 15–20 Hz | Плавный IK головы и луч фонарика, минимальный трафик |
| **Рыбалка и совместное вываживание** | **Host-Authoritative** | Ввод через `ServerRpc` → состояние в `NetworkVariable<FishingSnapshot>` | 20–30 Hz | Единая физика натяжения и позиции рыбы для N игроков |
| **Переноска тяжёлых объектов вдвоём** | **Host-Authoritative** | `ConfigurableJoint` на Хосте + `NetworkTransform` (`Unreliable`) | 30 Hz | Исключает борьбу за владение и «разрыв» объекта |
| **Лодка и плавучесть** | **Host-Authoritative** | Единая формула волн по `ServerTime` + `NetworkTransform` лодки | 30 Hz | Все видят одинаковую качку; игроки привязаны в локальных координатах |
| **Рэгдолл и перетаскивание тела** | **Host-Authoritative (Pelvis)** + Client-local limbs | Sync `Pelvis` (30 Hz) + `Chest/Head` (15 Hz) | 30 / 15 Hz | В 5 раз меньше трафика, чем синк всех костей, без потери физичности |
| **Угрозы (ИИ), урон, экономика, смена** | **Host-Authoritative** | `NetworkVariable` + `ClientRpc` для VFX/SFX | 10–20 Hz | Единое состояние мира, квоты, денег и смертей |
| **Голос (Vivox 3D) и громкость шума** | **Client-local (Vivox)** → Host (шум ИИ) | Vivox 3D position (10 Hz) + `VoiceNoiseServerRpc(byte)` (5 Hz) | 10 / 5 Hz | Минимальная нагрузка на Host, честная реакция ИИ на крики |

---

### 3.3. Движение игрока от первого лица

**Выбор:** **Client-Authoritative** (`ClientNetworkTransform` поверх стандартного `CharacterController`) с мягкой валидацией на Хосте.

**Обоснование:**
1. «ЗАО ПОСЛЕДНИЙ УЛОВ» — PvE-кооп для компании друзей (4–6 человек) поверх Unity Relay, где RTT часто составляет 60–150 мс.
2. Полностью Server-Authoritative движение с Client-Side Prediction и Reconciliation требует переписывания `CharacterController` под детерминированный откат (rollback), даёт тяжёлые артефакты (rubber-banding) при взаимодействии с качающейся лодкой и физическими объектами, но не решает никакой реальной проблемы в приватном PvE-лобби.
3. При Client-Authoritative локальный игрок получает мгновенный отклик WASD и мыши (0 мс задержки), а удалённые игроки плавно интерполируются с буфером `100 мс`.
4. **Sanity-проверки на Хосте:** если клиент телепортируется на аномальную дистанцию или проваливается ниже `Y = -50`, Хост принудительно возвращает его через `ForceTeleportClientRpc` (например, на палубу лодки или причал).

---

### 3.4. Физическая рыбалка и совместное вываживание (N игроков)

Симуляция клёва и борьбы с рыбой полностью **Host-Authoritative**.

```mermaid
sequenceDiagram
    participant P1 as Игрок 1 (Основной)
    participant P2 as Игрок 2 (Помощник)
    participant H as Host (NetworkFishingSession)

    P1->>H: CastLineServerRpc(origin, velocity)
    H-->>P1: FishHooked (FishingSnapshot: fishId, pos)
    H-->>P2: FishHooked (FishingSnapshot: fishId, pos)
    P2->>H: RequestAssistFishingServerRpc(sessionId)
    H-->>P2: AssistConfirmed (slotIndex = 1)
    loop 20 Hz во время вываживания
        P1->>H: ReelingInputServerRpc(pull=1.0, dirXZ, brake)
        P2->>H: ReelingInputServerRpc(pull=0.8, dirXZ, brake)
        Note over H: F_total = Sum(w_i * F_i) - F_fish(FSM)<br/>Обновление Tension [0..1], LineLength, FishPos
        H-->>P1: FishingSnapshot (FishPos, TensionByte, LineLen, StaminaByte)
        H-->>P2: FishingSnapshot (FishPos, TensionByte, LineLen, StaminaByte)
    end
```

**Механика расчёта на Хосте (`FishingSimulation`):**
- **Суммарный вектор тяги:** $\vec{F}_{\text{players}} = \sum_{i=1}^{N} (k_{\text{rod}} \cdot \text{staminaFactor}_i \cdot \text{pullInput}_i \cdot \vec{d}_i)$, где $\vec{d}_i$ — горизонтальный вектор от рыбы к игроку $i$. Если двое тянут в противоположные стороны, их векторы частично гасят друг друга (физически честный кооп!).
- **Состояние рыбы (FSM):** `Thrash` (рывки в стороны, высокий риск обрыва при полной тяге), `Dive` (уход на глубину), `Tired` (окно для быстрого подматывания), `SurfaceJump` (выпрыгивание из воды).
- **Натяжение лески (`Tension` $\in [0, 1]$):** растёт пропорционально $|\vec{F}_{\text{players}}| + |\vec{F}_{\text{fish}}|$ когда рыба в фазе `Thrash`/`Dive`. Если `Tension > 0.95` дольше `1.5 с` — обрыв лески.
- **Визуализация лески на клиентах (View):** леска **не синхронизируется по сегментам**. Каждый клиент локально строит кривую (12-точечная Verlet-цепь или квадратичная кривая Безье) между кончиком удочки и интерполированной позицией рта рыбы (`FishMouthSocket`), модулируя провисание значением `Tension`.

---

### 3.5. Физическая переноска тяжёлых объектов вдвоём (без джиттера и «разрыва»)

Тяжёлый улов (гигантский сом, мутант, ящик с топливом, тело товарища) имеет флаг `requiresTwoToCarry = true` или вес `> 45 кг` (один игрок идёт с сильным замедлением, двое — нормальной скоростью).

**Проблема:** если оба клиента напрямую двигают `Rigidbody`, возникает конфликт владения, джиттер и «телепортация» объекта.

**Архитектурное решение (Host-Side Dual ConfigurableJoint + Local Hand IK):**
1. Объект переноски (`NetworkCarryableObject`) всегда **Host-Authoritative** (`Rigidbody` активен в режиме динамики только на Хосте; на клиентах `Rigidbody.isKinematic = true` и управляется интерполированным `NetworkTransform`).
2. Объект имеет 2 (или более) точки хвата (`CarrySocket`: `FrontHandle`, `BackHandle`).
3. Когда Игрок A и Игрок B берут объект (`RequestGrabServerRpc(socketIdx)`), Хост привязывает к каждому сокету **кинематический якорь (`CarryJointAnchor`)**, который на Хосте повторяет позицию рук соответствующего игрока (с учётом его `ClientNetworkTransform` + yaw камеры).
4. Между якорями и `Rigidbody` объекта на Хосте создаются демпфированные **`ConfigurableJoint`s**:
   - `x/y/zMotion = ConfigurableJointMotion.Limited` (или `Free` с `LinearDrive`),
   - `PositionSpring = 1800–2500`, `PositionDamper = 120–180`, `MaximumForce = 4000` (ограничение `MaximumForce` гарантирует, что физика никогда не «взорвётся» при рывке).
5. **Защита от «разрыва» объекта (Anti-Stretch Constraint):**
   - Хост проверяет расстояние $D$ между игроками.
   - Если $D > D_{\text{soft}}$ (например, `2.6 м`), клиенты получают мягкую силу натяжения (локально добавляется корректирующий вектор к `CharacterController.Move` в сторону центра объекта, плюс лёгкое покачивание камеры — игрок физически *чувствует*, что напарник отстаёт).
   - Если $D > D_{\text{break}}$ (`3.5 м`) дольше `0.4 с` (например, один игрок упал за борт), Хост принудительно отцепляет дальнего игрока (`ForceDropClientRpc`).
6. **Устранение визуального джиттера рук на клиентах:**
   - На всех клиентах положение объекта плавно интерполируется (`NetworkTransform`, `Unreliable`, `30 Hz`, `Interpolate = true`).
   - Локальный контроллер рук (`TwoHandIKDriver` через `Animation Rigging`) притягивает кисти модели персонажа напрямую к трансформам `FrontHandle` / `BackHandle` **интерполированного** объекта. Руки всегда идеально лежат на объекте без «плавания».

---

### 3.6. Лодка с физикой плавучести и привязка игроков на палубе

#### Плавучесть (Host-Authoritative + Единая формула волн)
- Вода описывается суммой **4 волн Герстнера** (амплитуда, длина, крутизна, вектор направления).
- Одна и та же математическая функция реализована в `WaveHeightProvider.cs` (C#, с поддержкой Burst) и в `WaterWaves.hlsl` (Shader Graph).
- Параметры моря (`SeaState`: `waveScale`, `windDir`, `stormFactor`) и время (`NetworkManager.ServerTime.Time`) синхронизированы. Следовательно, **визуальная высота волны на каждом клиенте совпадает с физической высотой на Хосте с точностью до миллиметра**.
- На Хосте у `Rigidbody` лодки (`mass = 2500 кг`, пониженный `centerOfMass` на `Y = -0.8 м` для остойчивости) размещены **6 точек плавучести** (`BowPort`, `BowStarboard`, `MidPort`, `MidStarboard`, `SternPort`, `SternStarboard`). В `FixedUpdate` для каждой точки вычисляется глубина погружения $h = \text{GetWaveHeight}(x, z, t) - y_{\text{point}}$; при $h > 0$ прикладывается выталкивающая сила Архимеда + линейное и угловое демпфирование воды.
- Управление штурвалом: игрок за штурвалом шлёт `BoatHelmInputServerRpc(throttle [-1..1], steer [-1..1])` на `15 Hz`. Хост прикладывает тягу винта и момент руля.

#### Перемещение игроков на палубе без скольжения
Опора на стандартное трение PhysX между `CharacterController` и качающейся сетевой лодкой приводит к проваливанию и соскальзыванию при пинге > 40 мс.

**Решение — Локальная система координат палубы (`DeckRelativeTransform`):**
1. На палубе лодки расположен триггер `BoatDeckVolume` (с запасом по высоте).
2. Когда локальный игрок входит в объём палубы (и стоит на слое `BoatDeck`), он переходит в режим `IsOnBoat = true`:
   - В каждом кадре до `CharacterController.Move()` вычисляется смещение и поворот точки опоры лодки за `Time.deltaTime`, и игрок переносится вместе с палубой.
   - При сетевой синхронизации `DeckRelativeTransform` передаёт позицию и поворот игрока **в локальных координатах лодки** (`boatRoot.InverseTransformPoint(playerPos)` + `localYaw`) вместе с `NetworkObjectId` лодки.
3. На удалённых клиентах позиция игрока восстанавливается через `interpolatedBoatRoot.TransformPoint(syncedLocalPos)`.
4. **Результат:** даже при штормовой качке и пинге 150 мс игроки стоят на палубе монолитно, не скользят и не клипуют сквозь борт. Аналогично улов, сброшенный в трюм/ящик на палубе, переводится в локальное родительство лодки (`TrySetParent(boatNetObj)`).

---

### 3.7. Активный рэгдолл, смерть и перетаскивание тела товарища по сети

Передача трансформов всех 18 костей рэгдолла на 30 Hz съела бы > 60 KB/s на одно тело.

**Решение — Гибридный сетевой рэгдолл (`NetworkRagdollController`):**
1. **Смерть / потеря сознания:** Хост переключает состояние игрока в `LifeState.Dead` (или `Incapacitated`) и активирует физический рэгдолл из **9 упрощённых коллайдеров** (Pelvis, Spine/Chest, Head, 2×UpperArm, 2×Forearm, 2×Thigh/Calf).
2. **Сетевая синхронизация (минимальный трафик):**
   - Хост симулирует физику тела и синхронизирует только **корень `Pelvis` (позиция + кватернион, 30 Hz, `Unreliable`)** и опционально **локальные повороты `Chest` и `Head` (15 Hz, сжатие Smallest-Three Quaternion = 4 байта каждый)**.
   - На клиентах локальный рэгдолл ведёт `Pelvis` жёсткой пружиной/кинематикой к интерполированному `Pelvis` с Хоста, а конечности (руки/ноги) естественно «волочатся» под действием локальной гравитации и столкновений с полом. Трафик на 1 тело — **< 1.8 KB/s**.
3. **Перетаскивание тела товарища:** тело реализует тот же интерфейс `ICarryable` (см. раздел 3.5). Живой игрок хватает тело за воротник (`ChestHandle`) или ноги (`PelvisHandle`), Хост вешает `ConfigurableJoint` между рукой игрока и `Pelvis/Chest` рэгдолла — тело реалистично волочится по причалу и затаскивается в лодку для сдачи/реанимации.
4. **Активный рэгдолл при живом игроке (удары тварей, поскальзывание):** короткие реакции (толчок, падение на спину) проигрываются локально через `ActiveRagdollBlender` (подмешивание физического импульса к костям верхней части тела по `TriggerHitReactionClientRpc(Vector3 impulse, byte boneId)`), без отключения отзывчивого `CharacterController`.

---

### 3.8. Интеграция Vivox (3D Proximity Voice + передача шума для ИИ угроз)

#### Инициализация и 3D-позиционирование
1. При запуске игры: `UnityServices.InitializeAsync()` → `AuthenticationService.Instance.SignInAnonymouslyAsync()` → `VivoxService.Instance.InitializeAsync()` → `VivoxService.Instance.LoginAsync(options)`.
2. При входе в лобби/матч все игроки подключаются к единому позиционному каналу с именем `$"zao_voice_{lobbyId}"`:
   - `Channel3DProperties`:
     - `audibleDistance = 35` м (полное затухание),
     - `conversationalDistance = 3` м (полная громкость рядом),
     - `audioFadeIntensityByDistanceAudio = 1.15f`,
     - `audioFadeModel = AudioFadeModel.InverseByDistance`.
3. **Обновление 3D-позиции:** `VivoxPositionalUpdater` вызывает `VivoxService.Instance.Set3DPosition(headTransform.position, headTransform.position, headTransform.forward, headTransform.up, channelName)` **строго с частотой 10 Hz** (каждые 100 мс, и только если смещение > 0.15 м или поворот > 5°), чтобы не спамить нативный SDK.
4. **Спецэффекты голоса:** при погружении головы под воду или после смерти игрок переключается либо в приглушённый режим (низкая слышимость / спектральный фильтр), либо (для мёртвых) в отдельный 2D-канал наблюдателей, чтобы мёртвые не подсказывали живым.

#### Передача громкости микрофона для ИИ угроз
1. Локальный `MicNoiseReporter` считывает `AudioEnergy` локального участника Vivox (диапазон `0.0..1.0`, уже сглаженный и обработанный шумоподавлением Vivox).
2. Значение пропускается через настраиваемый порог (noise gate `> 0.08`, чтобы фоновый шум кулера ПК не агрил монстров), сглаживается скользящим окном `200 мс` и квантуется в `byte` (`0..255`).
3. С частотой **5 Hz** (только пока игрок говорит) клиент отправляет `ReportVoiceNoiseServerRpc(byte loudness)`.
4. На Хосте `NoiseStimulusBus` переводит `loudness` в акустический радиус:
   - Шёпот (`20–70`): **4–6 м**
   - Обычная речь (`71–160`): **12–16 м**
   - Крик / паника (`161–255`): **24–32 м** (×1.25 над открытой водой в тихую ночь).
5. Все `ThreatBrain` с компонентом `HearingSensor` в этом радиусе получают событие шума с координатами источника и переходят в состояние `Investigate` или `Hunt`.

---

## 4. Архитектура данных (ScriptableObjects) и система сохранений

### 4.1. Реестр и ScriptableObjects

Все игровые сущности описываются иммутабельными `ScriptableObject`. Для сетевой передачи строковые ID никогда не шлются — при старте `GameDatabaseSO` индексирует все ассеты в массивы и выдаёт им детерминированный `ushort NetId`.

#### `FishDataSO`
```csharp
[CreateAssetMenu(menuName = "ZAO/Data/FishData")]
public class FishDataSO : ScriptableObject
{
    public string id;                     // "fish_mutant_catfish"
    public string displayName;
    public FishRarity rarity;             // Common, Uncommon, Rare, Anomaly, Boss
    public Vector2 weightRangeKg;         // e.g. (12f, 65f)
    public int basePriceRubles;           // Цена за кг или базовую особь
    public bool requiresTwoToCarry;       // true для тяжёлого улова > 45 кг
    public float carryDragMultiplier;     // Замедление несущих
    [Header("Fishing Fight")]
    public float maxPullForce;            // Сопротивление при рывке (Н)
    public float stamina;                 // Выносливость рыбы
    public float thrashFrequency;         // Частота фаз рывков
    public Vector2 preferredDepthRange;   // Глубина обитания (м)
    public TimeOfDayFlags activeTimeMask; // Day | Dusk | Night
    [Header("Assets")]
    public NetworkObject worldPrefab;
    public Sprite encyclopediaIcon;
    [TextArea] public string encyclopediaLore;
}
```

#### `ThreatDataSO`
```csharp
[CreateAssetMenu(menuName = "ZAO/Data/ThreatData")]
public class ThreatDataSO : ScriptableObject
{
    public string id;                     // "threat_fog_angler"
    public string displayName;
    public ThreatDomain domain;           // Water, Land, Amphibious
    public float maxHealth;               // 0 = неуязвима (только отпугивание)
    [Header("Perception")]
    public float hearingSensitivity;      // Множитель радиуса слуха (Vivox)
    public float visionRangeMeters;
    public float visionFovDegrees;
    [Header("Movement & Combat")]
    public float patrolSpeed;
    public float chaseSpeed;
    public float attackDamage;
    public float attackCooldown;
    public int minShiftToSpawn;           // С какой смены может появиться
    public NetworkObject prefab;
}
```

#### `ShopItemSO`
```csharp
[CreateAssetMenu(menuName = "ZAO/Data/ShopItem")]
public class ShopItemSO : ScriptableObject
{
    public string id;                     // "item_heavy_rod_mk2"
    public string displayName;
    public ItemCategory category;         // Rod, Bait, Tool, BoatUpgrade, Consumable
    public int priceRubles;
    public int requiredShift;
    public float weightKg;
    public float durability;              // 0 = бесконечная
    public float powerStat;               // Например, прочность лески или яркость фонаря
    public GameObject handViewPrefab;
    public NetworkObject worldPickupPrefab;
    public Sprite icon;
}
```

#### `ShiftConfigSO`
```csharp
[CreateAssetMenu(menuName = "ZAO/Data/ShiftConfig")]
public class ShiftConfigSO : ScriptableObject
{
    public int shiftNumber;
    public int quotaRubles;               // План сдачи улова ЗАО
    public float shiftDurationSeconds;    // Например, 900 с (15 мин) цикл день→сумерки→ночь
    public Vector2 seaRoughnessRange;     // Амплитуда волн (0.2 = штиль, 1.0 = шторм)
    public float nightFogDensity;
    public int threatSpawnBudget;         // Бюджет очков угроз на карту
    public ThreatDataSO[] allowedThreats;
    public float anomalyFishChance;       // Шанс редких/аномальных рыб
}
```

#### `CharacterProfileSO`
```csharp
[CreateAssetMenu(menuName = "ZAO/Data/CharacterProfile")]
public class CharacterProfileSO : ScriptableObject
{
    public string id;                     // "char_petrovich"
    public string displayName;
    public Color defaultRaincoatColor;
    public float voicePitchOffset;        // Лёгкая настройка аудио-реплик/дыхания
    public GameObject thirdPersonModelPrefab;
    public GameObject firstPersonArmsPrefab;
    public Sprite portraitIcon;
}
```

### 4.2. Система сохранений (JSON в `Application.persistentDataPath`)

Сохранения разделены на **локальный профиль игрока** (привязан к ПК игрока) и **кампанию бригады** (хранится и загружается Хостом).

| Файл (`Application.persistentDataPath/Saves/`) | Владелец | Содержимое |
| :--- | :--- | :--- |
| `player_profile_v1.json` | Локальный клиент | Настройки графики, громкость, устройства Vivox, JSON ребиндов New Input System, открытые записи Энциклопедии рыб (ID, рекордный вес, количество пойманных), выбранный скин |
| `campaign_slot_{0..2}.json` | Хост сессии | Номер текущей смены, баланс рублей ЗАО, купленные апгрейды лодки, список предметов на борту, статистика выживших смен |

**Надёжность и версионирование:**
- Сериализация через `Newtonsoft.Json` (или `JsonUtility` с обёртками) с полем `public int schemaVersion = 1;` для безопасной миграции при патчах.
- **Атомарная запись:** данные сначала пишутся в `*.json.tmp`, затем старый файл копируется в `*.json.bak`, затем `.tmp` атомарно заменяет основной файл. Это полностью исключает повреждение сейва при вылете игры или отключении света.

---

## 5. Бюджеты производительности и графические пресеты

### 5.1. Целевое железо и бюджет кадра

- **Целевые GPU:** NVIDIA GTX 1650 (4 GB VRAM), RTX 3050 Laptop (4 GB VRAM), AMD RX 590 GME (8 GB VRAM).
- **Цель:** **1920×1080 @ 60 FPS** (полный кадр **≤ 16.67 мс**: бюджет CPU ≤ 9–10 мс, бюджет GPU ≤ 13–14 мс с запасом на скачки).
- **Лимит VRAM:** **≤ 2.8 GB** (критично для карт с 4 GB VRAM с учётом ~800 МБ под Windows DWM).

### 5.2. Геометрия, батчинг и текстуры

| Категория | Жёсткий бюджет | Примечания и оптимизация |
| :--- | :--- | :--- |
| **Персонаж (с экипировкой)** | **≤ 15 000 трис** (LOD0) | LOD1: 6 500 трис (15 м), LOD2: 2 500 трис (35 м), ≤ 60 костей, 1–2 материала |
| **Рыба** | **1 500 – 5 000 трис** | Мелкая: ≤ 1.5k, средняя: ≤ 3k, крупная/босс: ≤ 5k; LOD1 = 50% |
| **Лодка (корпус + палуба + рубка)** | **≤ 12 000 трис** | LOD0: 12k, LOD1: 5k (40 м); мелкие приборы — отдельные пропы с culling |
| **Угроза (монстр)** | **≤ 15 000 трис** | LOD0: 12–15k, LOD1: 6k |
| **Окружение (проп)** | **200 – 2 000 трис** | Обязательные LOD-ы для камней, домиков, причалов |
| **Весь кадр (в камере)** | **≤ 450 000 трис** | Целевой рабочий диапазон: 250k–380k трис с Occlusion Culling на причале |
| **Draw Calls / Batches** | **≤ 200 – 350 batches** | SetPass calls ≤ 70–90. **SRP Batcher ON**, **GPU Instancing ON** (доски, буи, камни, косяки рыб) |
| **Текстуры** | **512 – 2048 px** | Персонажи/лодка: 2048 px (атласы); рыбы/пропы: 512–1024 px. Упаковка **ORM** (R=AO, G=Roughness, B=Metallic) |
| **Сжатие и Mipmaps** | **BC7 / BC5 (DXT5 fallback)** | BC7 для Albedo/ORM, BC5 для Normal Maps. Mipmaps **ON**, **Mipmap Streaming ON** (бюджет 1536–2048 MB) |
| **Освещение** | **Baked GI + 1 Realtime Directional** | Статика причала запечена (Progressive GPU Lightmapper) + Light Probes. 1 Directional Light для цикла День/Сумерки/Ночь. |

### 5.3. Графические пресеты (Low / Medium / High)

Переключение пресетов реализовано через смену `UniversalRenderPipelineAsset` (`URP_Low`, `URP_Medium`, `URP_High`) + `QualitySettings` и локальный Volume-профиль.

| Параметр | Low (GTX 1650 запас / слабые ноутбуки) | Medium (Базовый 60 FPS для GTX 1650 / RX 590) | High (RTX 3050 / RX 590 с разгоном / мощные ПК) |
| :--- | :--- | :--- | :--- |
| **Render Scale** | `0.85` (с FSR 1.0 / STP) или `1.0` | `1.0` (1080p натив) | `1.0` (1080p натив) |
| **Сглаживание (AA)** | FXAA | SMAA (Medium) | SMAA (High) или MSAA 2x |
| **Тени Directional (разрешение)** | `1024 px`, 2 каскада | `2048 px`, 3 каскада | `2048 px`, 4 каскада |
| **Дальность теней** | `35 м` | `65 м` | `100 м` |
| **Доп. теневые источники света** | `0` (только Directional) | `1` (фонарик локального игрока, 512 px) | `2` (фонарик + прожектор лодки, 1024 px) |
| **Качество воды (Shader)** | Без преломления (Opaque Depth Tint), без отражений SSR | Depth-прозрачность, Planar/Probe reflection (низк.), пена | Полный Depth-fade, пена, спекуляр волн, Reflection Probe |
| **Туман** | Экспоненциальный (встроенный) | Height Fog (шейдерный, дешёвый) | Height Fog + локальные частицы тумана |
| **Постобработка (URP Volume)** | Tonemapping (ACES) + Vignette | + Bloom (Low) + Color Grading | + SSAO (Half-Res, 4 samples) + Bloom (High) |
| **Texture Mip Limit** | Half Res (`1`, экономия VRAM) | Full Res (`0`) | Full Res (`0`) |
| **LOD Bias** | `0.7` | `1.0` | `1.3` |
| **Дальность прорисовки (Far Clip)** | `250 м` (скрыто туманом) | `400 м` | `600 м` |

---

## 6. Пайплайн Blender → Unity

### 6.1. Стандарты моделирования и координат

- **Единицы измерения:** `1 Blender Meter = 1 Unity Unit (1 м)`. Рост персонажа: `1.80 м`, высота камеры глаз: `1.65 м`.
- **Система координат:** Blender (`Z-Up`, `-Y Forward`) → Unity (`Y-Up`, `+Z Forward`). Перед экспортом у всех мешей обязательно выполняется `Ctrl+A → Apply Rotation & Scale` (`Scale = (1, 1, 1)`).
- **Пивоты (Origin):**
  - Персонажи и пропы на полу: `(0, 0, 0)` в центре подошв / основания.
  - Лодка: в центре масс по уровню ватерлинии (`Y = 0` = спокойная вода).
  - Рыбы: в центре масс + пустой дочерний объект `MouthSocket` во рту (для крепления лески) и `CarryHandle_Front` / `CarryHandle_Back` для переноски.
- **Скелет (Humanoid Rig):**
  - Чистая иерархия деформирующих костей (`≤ 60 костей`), совместимая с Unity **Humanoid Avatar** (T-Pose или A-Pose).
  - Максимум **4 веса кости на вершину** (`Limit Total: 4`), `Deform Bones Only = True` при экспорте.
  - Наличие `Root` кости в `(0, 0, 0)` (отдельно от `Hips/Pelvis`).

### 6.2. Конвенция именования

| Префикс | Тип ассета | Пример |
| :--- | :--- | :--- |
| `SM_` | Static Mesh | `SM_Boat_FishingTrawler.fbx` |
| `SK_` | Skeletal Mesh | `SK_Char_Fisherman.fbx`, `SK_Fish_Catfish.fbx` |
| `ANIM_` | Animation Clip | `ANIM_Char_ReelHeavy.fbx` |
| `M_` | Material | `M_Boat_Hull_Rusty.mat` |
| `T_` | Texture (`_Albedo`, `_Normal`, `_ORM`) | `T_Boat_Hull_ORM.png` |

### 6.3. Настройки экспорта FBX и автоматизация через Python CLI

Для исключения человеческих ошибок (перевёрнутые оси, масштаб `100`, лишние камеры/лампы) экспорт из `ArtSource/` выполняется пакетным Python-скриптом Blender CLI:

```powershell
# Пример запуска пакетного экспорта из корня репозитория
blender --background "ArtSource\Characters\SK_Char_Fisherman.blend" --python "Tools\export_unity_fbx.py" -- "Assets\_Project\Art\Characters\Meshes\SK_Char_Fisherman.fbx"
```

Ключевые параметры `bpy.ops.export_scene.fbx` внутри `Tools/export_unity_fbx.py`:
```python
bpy.ops.export_scene.fbx(
    filepath=output_path,
    use_selection=False,
    object_types={'ARMATURE', 'MESH', 'EMPTY'}, # Без камер и ламп!
    global_scale=1.0,
    apply_scale_options='FBX_SCALE_ALL',        # Решает проблему 100x scale в Unity
    axis_forward='-Z',
    axis_up='Y',
    use_mesh_modifiers=True,
    mesh_smooth_type='FACE',
    add_leaf_bones=False,                       # Не засорять иерархию костей Unity
    use_armature_deform_only=True,
    bake_space_transform=True                   # Только для статических мешей (для SkinnedMesh: False)
)
```

### 6.4. Автоматическая валидация в Unity (`ArtImportPostprocessor.cs`)

В `Assets/_Project/Editor/ArtImportPostprocessor.cs` реализуется `AssetPostprocessor`:
- Автоматически отключает `sRGB` для текстур с суффиксом `_ORM` и `_Mask`, включает `NormalMap` для `_Normal`, выставляет компрессию `BC7` / `BC5` и `Streaming Mipmaps`.
- Автоматически настраивает `ModelImporter`: `Import Cameras = false`, `Import Lights = false`, `Mesh Compression = Medium`, `Read/Write = false` (кроме мешей с пометкой `_RW`).
- **Проверка бюджетов при импорте:** если импортируемый `SK_Char_*` превышает **15 000 трис**, `SK_Fish_*` > **5 000 трис** или `SM_Boat_*` > **12 000 трис**, в консоль Unity выводится явная ошибка `Debug.LogError` с указанием файла и перерасхода.

---

## 7. Пайплайн сборки Windows (.exe) и тестирования мультиплеера

### 7.1. Профили сборки (Unity 6 Build Profiles)

В Unity 6 используются **Build Profiles** (`File → Build Profiles`):

| Профиль | Scripting Backend | Назначение | Параметры |
| :--- | :--- | :--- | :--- |
| **`Win64_Dev`** | **Mono** | Быстрые локальные тесты мультиплеера (сборка за ~30 с) | `Development Build = ON`, `Autoconnect Profiler = ON`, `Script Debugging = ON`, консоль отладки и сетевой оверлей RNSM |
| **`Win64_Release`** | **IL2CPP** (Master/Release) | Финальные билды, замеры реального FPS на GTX 1650 / RX 590 | `Development Build = OFF`, `Managed Stripping = Low` (сохранить `link.xml` для NGO/Vivox/JSON), `LZ4HC` компрессия |

> **Важно:** перед проверкой FPS на целевых видеокартах тесты проводятся **только на `Win64_Release` (IL2CPP)**, так как Mono + Development Build добавляют 15–25% оверхеда на CPU.

### 7.2. Тестирование мультиплеера (3 уровня)

#### Уровень 1: Ежедневная разработка — Unity Multiplayer Play Mode (MPPM)
- В одном экземпляре Unity Editor включаются **1–3 Virtual Players** (итого до 4 игроков на одной машине без пересборки `.exe`).
- В `NetworkBootstrap` предусмотрен дев-переключатель **Transport Mode**:
  - `DirectLocalhost (127.0.0.1:7777)` — мгновенный старт за 1 секунду без походов в облако Relay (для отладки рыбалки, лодки, переноски).
  - `UnityRelay + Lobby` — для проверки реального matchmaking, Join Code и Vivox.

#### Уровень 2: Полный тест 4–6 игроков — локальные билды (.exe)
Для тестирования 4–6 игроков и реального потребления RAM/VRAM используется PowerShell-скрипт запуска (`Tools/launch_local_coop.ps1`), передающий CLI-аргументы:
```powershell
# Запуск 1 Хоста + 3 Клиентов в оконном режиме 960x540 с автоподключением
Start-Process ".\Builds\Win64_Dev\ZAO_Posledniy_Ulov.exe" -ArgumentList "-screen-fullscreen 0 -screen-width 960 -screen-height 540 -autoconnect host -profile DevHost"
Start-Sleep -Seconds 2
1..3 | ForEach-Object {
    Start-Process ".\Builds\Win64_Dev\ZAO_Posledniy_Ulov.exe" -ArgumentList "-screen-fullscreen 0 -screen-width 960 -screen-height 540 -autoconnect client -ip 127.0.0.1 -profile DevClient$_"
}
```

#### Уровень 3: Стресс-тест плохой сети (Network Simulator)
Перед закрытием каждого майлстоуна все критичные механики (ходьба по качающейся лодке, переноска вдвоём, вываживание вчетвером, перетаскивание тела) прогоняются через встроенный симулятор `UnityTransport.SetDebugSimulatorParameters`:
- **Профиль «Средний интернет»:** `packetDelayMs = 60`, `packetJitterMs = 15`, `packetDropRate = 1%`.
- **Профиль «Плохой интернет / Relay далеко»:** `packetDelayMs = 140`, `packetJitterMs = 30`, `packetDropRate = 3%`.

### 7.3. Чек-лист профилирования перед релизом

1. **Unity Profiler (GPU/CPU):** стабильные ≤ 16.6 мс на `Medium` в штормовую ночь с 6 игроками и включёнными фонариками.
2. **Frame Debugger:** проверка отсутствия разрыва SRP Batcher (все материалы лодки/причала/рыб должны батчиться).
3. **Memory Profiler:** пик VRAM ≤ 2.8 GB, 0 байт GC-аллокаций в `Update`/`FixedUpdate` (особенно в расчёте волн, верёвки и сетевых RPC).
4. **NGO Network Profiler:** исходящий трафик Хоста при 6 игроках ≤ 300 KB/s.
