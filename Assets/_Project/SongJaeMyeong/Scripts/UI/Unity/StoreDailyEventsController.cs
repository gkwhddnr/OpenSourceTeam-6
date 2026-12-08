using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using OpenSourceTeam6.Customers.Demo;
using OpenSourceTeam6.Customers.Unity;
using OpenSourceTeam6.UI.Core;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace OpenSourceTeam6.UI.Unity
{
    using Camera = UnityEngine.Camera;
    using Random = UnityEngine.Random;
    using Time = UnityEngine.Time;

    public enum DailyEventInteractKind
    {
        None = 0,
        CigarettePack = 1,
        CigaretteCustomer = 2,
        DiningTrash = 3,
        MessyShelf = 4,
        FloorDrain = 5,
        Shoplifter = 6,
        EmergencyPhone = 7,
        DiningCheckoutCustomer = 8
    }

    public sealed class DailyEventInteractableMarker : MonoBehaviour
    {
        public DailyEventInteractKind Kind { get; internal set; }
        public int SubId { get; internal set; }
    }

    /// <summary>
    /// 2~7일차 누적(+α) 편의점 이벤트 데모 컨트롤러.
    /// - 2일차: 바닥 오염/청소 (StoreCleanlinessEventController 연동)
    /// - 3일차: 담배 지정 판매 (카운터 3종 담배 픽업 -> 손님에게 전달/계산)
    /// - 4일차: 취식 쓰레기 정리 + 진상 손님 #1 (매대 어지럽히기)
    /// - 5일차: 랜덤 폭우 & 바닥 침수 + 문 근처 배수구 물 빼기
    /// - 6일차: 도둑 손님 검거 (10~15초) + 방화범 침입 & 전화기 경찰 신고 (실패 시 방화범 엔딩)
    /// - 7일차: 본사 감사관 순회 (기존 2~6일차 모든 이벤트 제한시간 단축 & 패널티 1.5배)
    /// </summary>
    public sealed class StoreDailyEventsController : MonoBehaviour
    {
        private static readonly string[] CigaretteBrandNames =
        {
            "말보로 레드",
            "에쎄 블루",
            "던힐 민트",
            "메비우스 골드",
            "레종 블랙",
            "보헴 화이트"
        };

        private static readonly Color[] CigaretteBrandColors =
        {
            new Color(0.84f, 0.22f, 0.20f, 1f),
            new Color(0.20f, 0.44f, 0.78f, 1f),
            new Color(0.22f, 0.62f, 0.42f, 1f),
            new Color(0.86f, 0.68f, 0.22f, 1f),
            new Color(0.26f, 0.27f, 0.31f, 1f),
            new Color(0.92f, 0.90f, 0.86f, 1f)
        };

        private static readonly string[] TroublemakerPreferredPrefabs =
        {
            "man_punk", "woman_punk", "man_pirate", "man_casual"
        };

        private static readonly string[] ShoplifterPreferredPrefabs =
        {
            "man_ninja"
        };

        private static readonly string[] ArsonistPreferredPrefabs =
        {
            "man_hazard"
        };

        private static readonly string[] PolicePreferredPrefabs =
        {
            "man_police", "woman_police"
        };

        private static readonly string[] AuditorPreferredPrefabs =
        {
            "man_business", "woman_business"
        };

        private enum SpillCustomerPhase
        {
            WalkingToDrop = 0,
            Leaving = 1
        }

        private sealed class ActiveSpillCustomer
        {
            public int Id;
            public SpillCustomerPhase Phase;
            public float PhaseTimer;
            public Vector3 DropPos;
            public GameObject NpcRoot;
            public NpcCharacterAnimation Animation;
            public Vector3[] PathCorners;
            public int PathCornerIndex;
        }

        private enum CigaretteCustomerPhase
        {
            None = 0,
            WalkingToCounter = 1,
            WaitingAtCounter = 2,
            AngryBeforeLeave = 3,
            Leaving = 4,
            ReceivingHandoff = 5
        }

        private enum TroublemakerPhase
        {
            WalkingToShelf = 0,
            MessingShelf = 1,
            Fleeing = 2
        }

        private sealed class ActiveTroublemaker
        {
            public int Id;
            public TroublemakerPhase Phase;
            public float PhaseTimer;
            public string ShelfObjName;
            public string ShelfItemsGroupName;
            public string ShelfLabel;
            public StoreItemCategory ShelfCategory;
            public Vector3 ShelfPos;
            public Vector3 ShelfLookTarget;
            public Vector3 OutwardDir;
            public Bounds ShelfBounds;
            public bool MessSpawned;
            public GameObject NpcRoot;
            public NpcCharacterAnimation Animation;
            public Vector3[] PathCorners;
            public int PathCornerIndex;
        }

        private enum ShoplifterPhase
        {
            None = 0,
            EnteringToShelf = 1,
            Scouting = 2,
            Stealing = 3,
            Fleeing = 4,
            Surrendered = 5
        }

        private enum ArsonistPhase
        {
            None = 0,
            EnteringStore = 1,
            Threatening = 2,
            PoliceResponding = 3,
            PoliceArresting = 4,
            PoliceEscortingOut = 5
        }

        private enum AuditorPhase
        {
            None = 0,
            Entering = 1,
            Patrolling = 2,
            Inspecting = 3,
            Leaving = 4
        }

        private sealed class ActiveTrashSpot
        {
            public int Id;
            public int SeatIndex = -1;
            public Vector3 Position;
            public Vector3 CleanApproachPos;
            public GameObject Root;
            public float AgeSeconds;
            public float NextPenaltyAt;
        }

        private enum DiningCustomerPhase
        {
            WalkingToShelf = 0,
            SelectingItem = 1,
            WalkingToCounter = 2,
            WaitingCheckout = 3,
            WalkingToSeat = 4,
            SittingDown = 5,
            Eating = 6,
            Leaving = 7,
            StandingUp = 8
        }

        private struct DiningSeatSlot
        {
            public int Index;
            public Vector3 SeatPos;
            public float StoolTopY;
            public Vector3 ApproachPos;
            public Vector3 FacingDir;
            public Vector3 TableFoodPos;
        }

        private sealed class ActiveDiningCustomer
        {
            public int Id;
            public DiningSeatSlot Seat;
            public DiningCustomerPhase Phase;
            public float PhaseTimer;
            public float EatDuration;
            public int EatAudioStage;
            public StoreItemCategory ShelfCategory;
            public string ShelfLabel;
            public string PickedItemId;
            public string ItemLabel;
            public int ItemPriceWon;
            public bool CheckoutCommitted;
            public GameObject HiddenShelfVisual;
            public Vector3 ShelfStandPos;
            public Vector3 ShelfLookPos;
            public Vector3 CounterStandPos;
            public bool PickedUpItemProp;
            public float StaffCheckoutTimer;
            public float CheckoutPatienceSeconds;
            public GameObject NpcRoot;
            public NpcCharacterAnimation Animation;
            public AudioSource EatAudioSource;
            public GameObject CarriedItemRoot;
            public GameObject MealRoot;
            public Vector3[] PathCorners;
            public int PathCornerIndex;
            public bool SeatHeightAligned;
        }

        private sealed class ThrownShelfItem
        {
            public GameObject OriginalObject;
            public Transform Transform;
            public Vector3 PivotToCenterLocal;
            public Vector3 LocalHalfExtents;
            public Vector3 OriginalPosition;
            public Quaternion OriginalRotation;
            public Vector3 Position;
            public Quaternion Rotation;
            public Vector3 Velocity;
            public Vector3 AngularAxis;
            public float AngularSpeedDeg;
            public float LaunchDelay;
            public float Restitution;
            public Bounds ClampBounds;
            public bool Launched;
            public bool ClearedShelfFace;
            public bool Settled;
            public Vector3 ReturnStartPosition;
            public Quaternion ReturnStartRotation;
            public float ReturnProgress;
            public bool Returning;
            public bool Returned;
        }

        private sealed class ActiveMessyShelf
        {
            public int Id;
            public string ShelfObjName;
            public string ShelfLabel;
            public StoreItemCategory ShelfCategory;
            public Vector3 Position;
            public GameObject Root;
            public float AgeSeconds;
            public float NextPenaltyAt;
            public float FloorTopY;
            public Bounds AisleClampBounds;
            public bool PlayedFloorImpactSfx;
            public bool StockRestored;
            public float CleanProgress01;
            public bool ReturnOrderSorted;
            public float NextReturnSfxTime;
            public List<GameObject> HiddenOriginals;
            public List<ThrownShelfItem> ThrownItems;
        }

        [Header("Auto Scheduler Settings (Demo)")]
        [SerializeField] private bool autoEventsEnabled = true;
        [SerializeField, Min(3f)] private float autoEventMinIntervalSeconds = 18f;
        [SerializeField, Min(5f)] private float autoEventMaxIntervalSeconds = 28f;
        [SerializeField, Min(1.5f)] private float playerInteractDistance = 3.2f;
        [SerializeField] private bool showTopEventBanner;
        [SerializeField] private bool showCustomerOverheadMarkers;

        [Header("Base Timers & Reputation Penalties (Scaled by Day 7 Auditor)")]
        [SerializeField] private float cigaretteOrderLimitSeconds = 25f;
        [SerializeField] private int cigaretteRewardWon = 4500;
        [SerializeField, Min(1f)] private float cigaretteFailReputationPenalty = 12f;

        [SerializeField] private float diningEatDurationSeconds = 7.5f;
        [SerializeField] private float trashGraceSeconds = 20f;
        [SerializeField] private float trashPenaltyIntervalSeconds = 12f;
        [SerializeField, Min(1f)] private float trashReputationPenalty = 5f;

        [SerializeField] private float messyShelfGraceSeconds = 20f;
        [SerializeField] private float messyShelfPenaltyIntervalSeconds = 12f;
        [SerializeField, Min(1f)] private float messyShelfReputationPenalty = 8f;
        [SerializeField, Min(1f)] private float messyShelfCleanHoldSeconds = 3.5f;

        [SerializeField] private float rainStormDurationSeconds = 26f;
        [SerializeField] private float floodRisePerSecond = 0.055f;
        [SerializeField] private float floodDrainHoldPerSecond = 0.36f;
        [SerializeField] private float floodCustomerEvictThreshold = 0.75f;
        [SerializeField, Min(1f)] private float floodReputationPenalty = 8f;

        [SerializeField] private float shoplifterLimitSeconds = 13f;
        [SerializeField, Min(1f)] private float shoplifterEscapeReputationPenalty = 18f;
        [SerializeField] private float arsonistLimitSeconds = 18f;

        private StoreInventoryManager inventoryManager;
        private StoreUiSessionController uiController;
        private NpcPopulationController npcPopulation;
        private StoreCleanlinessEventController cleanlinessController;

        private Transform propsRoot;
        private readonly List<Material> createdMaterials = new List<Material>();
        private int nextEntityId = 1;
        private int currentDay = 1;
        private float nextAutoEventCountdown = 12f;
        private bool hasTriggeredRainThisDay;

        // Day 2: Debug/Triggered entering spill customer
        private readonly List<ActiveSpillCustomer> activeSpillCustomers = new List<ActiveSpillCustomer>();

        // Day 3: Real back-wall cigarette packs + active order
        private readonly List<int> availableCigaretteBrands = new List<int>();
        private readonly Dictionary<int, Vector3> cigaretteBrandShelfPositions = new Dictionary<int, Vector3>();
        private bool hasBoundBackWallCigarettes;
        private bool hasCigaretteOrder;
        private int requestedCigaretteIndex = -1;
        private int playerHeldCigaretteIndex = -1;
        private float cigaretteRemainingSeconds;
        private CigaretteCustomerPhase cigarettePhase;
        private float cigarettePhaseTimer;
        private GameObject cigaretteCustomerObj;
        private NpcCharacterAnimation cigaretteCustomerAnim;
        private GameObject cigaretteOverheadMarker;
        private Vector3[] cigarettePathCorners;
        private int cigarettePathCornerIndex;

        // Day 4: Dining customer -> Dining trash + Messy shelf troublemaker
        private readonly List<ActiveDiningCustomer> activeDiningCustomers = new List<ActiveDiningCustomer>();
        private readonly List<ActiveTrashSpot> activeTrashes = new List<ActiveTrashSpot>();
        private readonly List<ActiveMessyShelf> activeMessyShelves = new List<ActiveMessyShelf>();
        private readonly List<ActiveTroublemaker> activeTroublemakers = new List<ActiveTroublemaker>();
        private int playerHoldingMessyShelfId = -1;
        private NpcCharacterRoster cachedRoster;

        // Day 5: Rain & Flooding + Floor drain
        private const float FloodEmptyThreshold = 0.01f;
        private GameObject floorDrainObj;
        private Transform floorDrainGratePivot;
        private Vector3 floorDrainPos;
        private GameObject floodPlaneObj;
        private Renderer floodPlaneRenderer;
        private MaterialPropertyBlock floodMpb;
        private float cachedFloodFloorTopY;
        private bool isRainStormActive;
        private float rainStormRemainingSeconds;
        private float floodLevel01;
        private float floodPenaltyTickTimer;
        private bool customersBlockedByFlood;
        private bool isPlayerHoldingDrain;
        private float employeeDrainHoldRemaining;
        private float drainOpenAnim01;
        private bool wasDrainVisuallyOpen;

        // Day 6: Shoplifter + Arsonist + Emergency Phone (Right Counter Smartphone)
        private GameObject emergencyPhoneObj;
        private Renderer emergencyPhoneBeaconRenderer;
        private Material emergencyPhoneScreenMat;
        private bool hasShoplifter;
        private ShoplifterPhase shoplifterPhase;
        private float shoplifterPhaseTimer;
        private GameObject shoplifterObj;
        private NpcCharacterAnimation shoplifterAnim;
        private GameObject shoplifterOverheadMarker;
        private Vector3 shoplifterShelfPos;
        private Vector3 shoplifterShelfLookPos;
        private Vector3[] shoplifterPathCorners;
        private int shoplifterPathCornerIndex;
        private float shoplifterRemainingSeconds;

        private bool hasArsonist;
        private ArsonistPhase arsonistPhase;
        private float arsonistPhaseTimer;
        private GameObject arsonistObj;
        private NpcCharacterAnimation arsonistAnim;
        private GameObject arsonistFlameRoot;
        private GameObject arsonistGasCanRoot;
        private Transform arsonistGasSpoutTip;
        private GameObject arsonistGasStreamObj;
        private GameObject arsonistGasPuddleObj;
        private Vector3 arsonistGasPuddleOrigin;
        private bool arsonistGasPouringActive;
        private float arsonistPourElapsed;
        private Vector3[] arsonistPathCorners;
        private int arsonistPathCornerIndex;
        private float arsonistRemainingSeconds;

        // Day 6-B Police arrest & escort + 112 Keypad Modal
        private const float PoliceArrestDurationSeconds = 2.65f;
        private const float PoliceCuffStartSeconds = 1.10f;
        private const float PoliceCuffSnapSeconds = 1.75f;
        private GameObject policeOfficerObj;
        private NpcCharacterAnimation policeOfficerAnim;
        private Vector3[] policePathCorners;
        private int policePathCornerIndex;
        private bool policePlayedDoorEnterChime;
        private bool policePlayedDoorExitChime;
        private bool policeHandcuffsSnapped;
        private EscortHandcuffs arsonistHandcuffs;

        private GameObject emergencyKeypadCanvasObj;
        private GameObject emergencyKeypadModalRootObj;
        private Text emergencyKeypadCountdownText;
        private Text emergencyKeypadDigitsText;
        private Text emergencyKeypadHintText;
        private string emergencyKeypadInput = string.Empty;
        private bool isEmergencyKeypadOpen;
        private float emergencyKeypadAutoCloseAt = -1f;
        private float emergencyKeypadErrorClearAt = -1f;
        private IDisposable emergencyKeypadModalLock;
        private AudioSource emergencyAudioSource;
        private AudioSource emergencySirenAudioSource;
        private AudioSource drainWaterAudioSource;
        private AudioSource drainWaterBoostAudioSource;
        private AudioSource shoplifterFootstepAudioSource;
        private AudioSource arsonistPourAudioSource;
        private AudioSource arsonistLighterAudioSource;
        private AudioClip[] emergencyDtmfClips;
        private AudioClip emergencyErrorClip;
        private AudioClip emergencySirenClip;
        private bool emergencySirenClipIsProcedural;
        private float emergencySirenTargetGain;
        private AudioClip shelfCrashClip;
        private AudioClip drainWaterClip;
        private AudioClip gasolinePourClip;
        private AudioClip lighterIgniteClip;
        private AudioClip shoplifterFootstepClip;
        private bool hasLoadedCustomDailySfx;
        private bool arsonistNextStepIsLighter;
        private float arsonistActionAudioTimer;
        private float arsonistActionAudioDuration;
        private Coroutine employeeDialToneCoroutine;

        // Day 7: HQ Auditor
        private bool isAuditorActive;
        private AuditorPhase auditorPhase;
        private float auditorPhaseTimer;
        private GameObject auditorObj;
        private NpcCharacterAnimation auditorAnim;
        private Vector3[] auditorPathCorners;
        private int auditorPathCornerIndex;
        private int auditorWaypointIndex;
        private readonly Vector3[] auditorPatrolPoints =
        {
            new Vector3(-3.0f, 0f, 2.3f),
            new Vector3(0.2f, 0f, 2.3f),
            new Vector3(3.0f, 0f, 1.8f),
            new Vector3(-1.2f, 0f, -0.4f)
        };

        // Top alert HUD banner
        private GameObject alertBannerObj;
        private Text alertBannerText;
        private Image alertBannerBg;
        private readonly StringBuilder statusBuilder = new StringBuilder(256);

        public bool AutoEventsEnabled
        {
            get => autoEventsEnabled;
            set => autoEventsEnabled = value;
        }

        public bool IsAuditorActive => isAuditorActive;
        public bool HasCigaretteOrder => hasCigaretteOrder;
        public int ActiveDiningCustomerCount => activeDiningCustomers.Count;
        public int ActiveTrashCount => activeTrashes.Count;
        public int ActiveMessyShelfCount => activeMessyShelves.Count;
        public bool IsRainStormActive => isRainStormActive;
        public float FloodLevel01 => floodLevel01;
        public bool HasShoplifter => hasShoplifter;
        public bool HasArsonist => hasArsonist;
        public bool CanReportArsonist =>
            arsonistObj != null &&
            (arsonistPhase == ArsonistPhase.EnteringStore || arsonistPhase == ArsonistPhase.Threatening);
        public bool IsPoliceHandlingArsonist =>
            arsonistPhase == ArsonistPhase.PoliceResponding ||
            arsonistPhase == ArsonistPhase.PoliceArresting ||
            arsonistPhase == ArsonistPhase.PoliceEscortingOut;
        public bool IsEmergencyPhoneKeypadOpen => isEmergencyKeypadOpen;
        public float TimeLimitScale => DailyEventRules.GetTimeLimitScale(isAuditorActive);
        public float PenaltyMultiplier => DailyEventRules.GetPenaltyMultiplier(isAuditorActive);

        public int ScalePenaltyForAuditor(int basePenaltyWon)
        {
            return DailyEventRules.ComputeEffectivePenaltyWon(basePenaltyWon, isAuditorActive);
        }

        public bool IsCategoryMessy(StoreItemCategory category)
        {
            for (int i = 0; i < activeMessyShelves.Count; i++)
            {
                if (activeMessyShelves[i].ShelfCategory == category)
                {
                    return true;
                }
            }
            return false;
        }

        public int ActiveTotalEventCount =>
            (cleanlinessController != null ? cleanlinessController.ActiveSpillCount : 0) +
            activeSpillCustomers.Count +
            (cigaretteCustomerObj != null && cigarettePhase != CigaretteCustomerPhase.Leaving ? 1 : 0) +
            activeDiningCustomers.Count +
            activeTrashes.Count +
            activeMessyShelves.Count +
            activeTroublemakers.Count +
            (isRainStormActive || floodLevel01 > 0.05f ? 1 : 0) +
            (shoplifterObj != null && shoplifterPhase != ShoplifterPhase.Surrendered ? 1 : 0) +
            (arsonistObj != null && !IsPoliceHandlingArsonist ? 1 : 0);

        public void Initialize(
            StoreInventoryManager manager,
            StoreUiSessionController ui,
            NpcPopulationController population,
            StoreCleanlinessEventController cleanliness)
        {
            if (manager != null) inventoryManager = manager;
            if (ui != null) uiController = ui;
            if (population != null) npcPopulation = population;
            if (cleanliness != null) cleanlinessController = cleanliness;
        }

        public void ResetForDay(int dayNumber)
        {
            currentDay = DailyEventRules.ClampDay(dayNumber);
            ClearAllActiveEvents(restoreRainAndCustomers: true);
            DestroyAuditorImmediately();
            EnsureStaticPropsCreated();
            hasTriggeredRainThisDay = false;
            nextAutoEventCountdown = Random.Range(8f, 14f);

            bool shouldStartAuditor = DailyEventRules.IsUnlockedOnDay(DailyEventType.HqAuditor, currentDay);
            SetHqAuditorActive(shouldStartAuditor, announce: shouldStartAuditor);
            RefreshStaticPropsVisibility();
            UpdateAlertBanner();
        }

        public void ClearAllActiveEvents(bool restoreRainAndCustomers = true)
        {
            for (int i = 0; i < activeSpillCustomers.Count; i++)
            {
                if (activeSpillCustomers[i].NpcRoot != null) Destroy(activeSpillCustomers[i].NpcRoot);
            }
            activeSpillCustomers.Clear();

            ClearCigaretteOrder();

            for (int i = 0; i < activeDiningCustomers.Count; i++)
            {
                ActiveDiningCustomer diner = activeDiningCustomers[i];
                if (!diner.CheckoutCommitted && !string.IsNullOrEmpty(diner.PickedItemId))
                {
                    inventoryManager?.ReturnEventPickedShelfItem(diner.PickedItemId, diner.HiddenShelfVisual);
                }
                if (diner.CarriedItemRoot != null) Destroy(diner.CarriedItemRoot);
                if (diner.MealRoot != null) Destroy(diner.MealRoot);
                if (diner.NpcRoot != null) Destroy(diner.NpcRoot);
            }
            activeDiningCustomers.Clear();

            for (int i = 0; i < activeTrashes.Count; i++)
            {
                if (activeTrashes[i].Root != null) Destroy(activeTrashes[i].Root);
            }
            activeTrashes.Clear();

            for (int i = 0; i < activeMessyShelves.Count; i++)
            {
                RestoreMessyShelfOriginals(activeMessyShelves[i]);
                if (activeMessyShelves[i].Root != null) Destroy(activeMessyShelves[i].Root);
            }
            activeMessyShelves.Clear();
            playerHoldingMessyShelfId = -1;

            for (int i = 0; i < activeTroublemakers.Count; i++)
            {
                if (activeTroublemakers[i].NpcRoot != null) Destroy(activeTroublemakers[i].NpcRoot);
            }
            activeTroublemakers.Clear();

            isRainStormActive = false;
            rainStormRemainingSeconds = 0f;
            floodLevel01 = 0f;
            floodPenaltyTickTimer = 0f;
            isPlayerHoldingDrain = false;
            employeeDrainHoldRemaining = 0f;
            drainOpenAnim01 = 0f;
            wasDrainVisuallyOpen = false;
            StopDrainWaterLoopImmediate();
            if (floorDrainGratePivot != null) floorDrainGratePivot.localRotation = Quaternion.identity;
            UpdateFloodPlaneVisual(isRainingNow: false);

            if (restoreRainAndCustomers)
            {
                uiController?.SetWeatherRainOverride(false);
                RestoreCustomersAfterFlood();
            }

            ClearShoplifter();
            ClearArsonist();
            cleanlinessController?.ResetForDay(currentDay);
            UpdateAlertBanner();
        }

        private void OnDestroy()
        {
            CloseEmergencyPhoneKeypad(playCloseSfx: false);
            StopDrainWaterLoopImmediate();
            StopEmergencySirenLoopImmediate();
            StopShoplifterFootstepsImmediate();
            StopArsonistPourAudioImmediate();
            StopArsonistLighterAudioImmediate();
            ReleaseArsonistHandcuffs();
            if (employeeDialToneCoroutine != null)
            {
                StopCoroutine(employeeDialToneCoroutine);
                employeeDialToneCoroutine = null;
            }
            for (int i = 0; i < activeMessyShelves.Count; i++)
            {
                RestoreMessyShelfOriginals(activeMessyShelves[i]);
            }
            if (propsRoot != null)
            {
                Destroy(propsRoot.gameObject);
                propsRoot = null;
            }

            for (int i = 0; i < createdMaterials.Count; i++)
            {
                if (createdMaterials[i] != null) Destroy(createdMaterials[i]);
            }
            createdMaterials.Clear();

            if (alertBannerObj != null)
            {
                Destroy(alertBannerObj);
                alertBannerObj = null;
            }
            if (emergencyKeypadCanvasObj != null)
            {
                Destroy(emergencyKeypadCanvasObj);
                emergencyKeypadCanvasObj = null;
                emergencyKeypadModalRootObj = null;
            }
            ReleaseEmergencyProceduralClips();
        }

        private void Update()
        {
            if (uiController == null) uiController = FindAnyObjectByType<StoreUiSessionController>();
            if (inventoryManager == null) inventoryManager = GetComponent<StoreInventoryManager>();
            if (npcPopulation == null) npcPopulation = FindAnyObjectByType<NpcPopulationController>();
            if (cleanlinessController == null) cleanlinessController = GetComponent<StoreCleanlinessEventController>();

            if (uiController == null || inventoryManager == null) return;

            bool isPlayableInGame = uiController.CurrentMode == UiScreenMode.InGame &&
                                    !uiController.IsPauseMenuOpen &&
                                    !uiController.IsSettingsOpen &&
                                    !uiController.IsTransitionFading &&
                                    !StoreStartupLoadingWarmup.IsWarmingUp;

            SetAllEventAnimationsPaused(!isPlayableInGame);

            if (!isPlayableInGame)
            {
                isPlayerHoldingDrain = false;
                StopDrainWaterLoopImmediate();
                if (uiController.CurrentMode != UiScreenMode.InGame)
                {
                    StopEmergencySirenLoopImmediate();
                    StopShoplifterFootstepsImmediate();
                    StopArsonistPourAudioImmediate();
                    StopArsonistLighterAudioImmediate();
                }
                if (isEmergencyKeypadOpen)
                {
                    CloseEmergencyPhoneKeypad(playCloseSfx: false);
                }
                if (alertBannerObj != null && alertBannerObj.activeSelf)
                {
                    alertBannerObj.SetActive(false);
                }
                return;
            }

            EnsureStaticPropsCreated();
            RefreshStaticPropsVisibility();

            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            if (autoEventsEnabled && currentDay >= 3)
            {
                TickAutoEventScheduler(dt);
            }

            TickSpillCustomers(dt);
            TickCigaretteOrder(dt);
            TickDiningCustomers(dt);
            TickDiningTrash(dt);
            TickMessyShelves(dt);
            TickRainAndFlooding(dt);
            TickShoplifter(dt);
            TickArsonist(dt);
            TickEmergencyPhoneKeypad();
            TickHqAuditor(dt);
            UpdateAlertBanner();
        }

        private void LateUpdate()
        {
            arsonistHandcuffs?.UpdatePose();
            SyncArsonistGasCanToHandPose(Time.deltaTime);
        }

        private void SetAllEventAnimationsPaused(bool paused)
        {
            for (int i = 0; i < activeSpillCustomers.Count; i++) activeSpillCustomers[i].Animation?.SetPaused(paused);
            cigaretteCustomerAnim?.SetPaused(paused);
            for (int i = 0; i < activeDiningCustomers.Count; i++)
            {
                activeDiningCustomers[i].Animation?.SetPaused(paused);
                AudioSource eatSrc = activeDiningCustomers[i].EatAudioSource;
                if (eatSrc != null)
                {
                    if (paused) eatSrc.Pause();
                    else eatSrc.UnPause();
                }
            }
            for (int i = 0; i < activeTroublemakers.Count; i++) activeTroublemakers[i].Animation?.SetPaused(paused);
            shoplifterAnim?.SetPaused(paused);
            arsonistAnim?.SetPaused(paused);
            policeOfficerAnim?.SetPaused(paused);
            auditorAnim?.SetPaused(paused);

            if (drainWaterAudioSource != null)
            {
                if (paused) drainWaterAudioSource.Pause();
                else drainWaterAudioSource.UnPause();
            }
            if (drainWaterBoostAudioSource != null)
            {
                if (paused) drainWaterBoostAudioSource.Pause();
                else drainWaterBoostAudioSource.UnPause();
            }
            if (emergencySirenAudioSource != null)
            {
                if (paused) emergencySirenAudioSource.Pause();
                else emergencySirenAudioSource.UnPause();
            }
            if (shoplifterFootstepAudioSource != null)
            {
                if (paused) shoplifterFootstepAudioSource.Pause();
                else shoplifterFootstepAudioSource.UnPause();
            }
            if (arsonistPourAudioSource != null)
            {
                if (paused) arsonistPourAudioSource.Pause();
                else arsonistPourAudioSource.UnPause();
            }
            if (arsonistLighterAudioSource != null)
            {
                if (paused) arsonistLighterAudioSource.Pause();
                else arsonistLighterAudioSource.UnPause();
            }
        }

        // =========================================================================
        // Public Trigger API (Used by both Auto Scheduler & F8 Debug Controller)
        // =========================================================================

        public bool TriggerEvent(DailyEventType eventType)
        {
            EnsureStaticPropsCreated();

            switch (eventType)
            {
                case DailyEventType.FloorSpill:
                    return SpawnSpillCustomerEvent();

                case DailyEventType.CigaretteOrder:
                    return StartCigaretteOrder();

                case DailyEventType.DiningTrash:
                    return SpawnDiningCustomerEvent();

                case DailyEventType.MessyShelf:
                    return SpawnMessyShelfEvent();

                case DailyEventType.RainFlooding:
                    return StartRainFloodingEvent();

                case DailyEventType.Shoplifter:
                    return SpawnShoplifterEvent();

                case DailyEventType.Arsonist:
                    return SpawnArsonistEvent();

                case DailyEventType.HqAuditor:
                    SetHqAuditorActive(!isAuditorActive, announce: true);
                    return true;

                default:
                    return false;
            }
        }

        public void AddDebugFloodLevel(float delta01)
        {
            EnsureStaticPropsCreated();
            floodLevel01 = Mathf.Clamp01(floodLevel01 + delta01);
            UpdateFloodPlaneVisual(uiController != null && uiController.IsRainWeather);
            EvaluateFloodCustomerBlock();
            UpdateAlertBanner();
        }

        public void SetHqAuditorActive(bool active, bool announce)
        {
            isAuditorActive = active;
            cleanlinessController?.SetPressureModifier(TimeLimitScale, PenaltyMultiplier);

            if (active)
            {
                EnsureStaticPropsCreated();
                if (auditorObj == null)
                {
                    Vector3 spawnOutside = ResolveDoorOutsideSpawnPosition();
                    auditorObj = SpawnAnimatedEventCustomer(
                        "Demo_HqAuditor_NPC",
                        spawnOutside,
                        out auditorAnim,
                        AuditorPreferredPrefabs,
                        overheadBadgeColor: new Color(0.95f, 0.85f, 0.25f, 1f),
                        addClipboard: true);
                }

                auditorWaypointIndex = 0;
                auditorPhase = AuditorPhase.Entering;
                auditorPhaseTimer = 0f;
                auditorPathCorners = ComputeEntrancePath(auditorObj.transform.position, auditorPatrolPoints[0]);
                auditorPathCornerIndex = 0;
                ShowPreferredAnimation(auditorAnim, NpcAnimationState.WalkTexting, NpcAnimationState.Walk);

                if (announce)
                {
                    NotifyFeedback(
                        CommandFeedbackKind.SystemOrMoveError,
                        "AUDITOR_ON",
                        "[7일차 본사 감사관] 본사 감사관이 매장으로 들어와 점검을 시작합니다! 모든 이벤트 제한시간 40% 단축 · 패널티 1.5배!");
                    uiController?.AudioPlayer?.PlaySfx(StoreSfxId.StoreDoorChime);
                }
            }
            else
            {
                if (auditorObj != null)
                {
                    auditorPhase = AuditorPhase.Leaving;
                    auditorPhaseTimer = 0f;
                    auditorPathCorners = ComputeExitPath(auditorObj.transform.position);
                    auditorPathCornerIndex = 0;
                    ShowPreferredAnimation(auditorAnim, NpcAnimationState.WalkTexting, NpcAnimationState.Walk);
                }

                if (announce)
                {
                    NotifyFeedback(
                        CommandFeedbackKind.Info,
                        "AUDITOR_OFF",
                        "[본사 감사관] 감사관이 점검을 마치고 퇴장합니다. 이벤트 제한시간이 정상으로 돌아옵니다.");
                }
            }

            UpdateAlertBanner();
        }

        private void DestroyAuditorImmediately()
        {
            isAuditorActive = false;
            auditorPhase = AuditorPhase.None;
            auditorPhaseTimer = 0f;
            auditorPathCorners = null;
            auditorPathCornerIndex = 0;
            auditorAnim = null;
            if (auditorObj != null)
            {
                Destroy(auditorObj);
                auditorObj = null;
            }
        }

        // =========================================================================
        // Auto Cumulative (+α) Scheduler
        // =========================================================================

        private void TickAutoEventScheduler(float dt)
        {
            nextAutoEventCountdown -= dt;
            if (nextAutoEventCountdown > 0f) return;

            float minGap = isAuditorActive ? autoEventMinIntervalSeconds * 0.7f : autoEventMinIntervalSeconds;
            float maxGap = isAuditorActive ? autoEventMaxIntervalSeconds * 0.7f : autoEventMaxIntervalSeconds;
            nextAutoEventCountdown = Random.Range(Mathf.Max(6f, minGap), Mathf.Max(10f, maxGap));

            List<DailyEventType> candidates = new List<DailyEventType>(6);
            if (DailyEventRules.IsUnlockedOnDay(DailyEventType.CigaretteOrder, currentDay) && cigaretteCustomerObj == null)
            {
                candidates.Add(DailyEventType.CigaretteOrder);
            }
            if (DailyEventRules.IsUnlockedOnDay(DailyEventType.DiningTrash, currentDay) &&
                activeTrashes.Count + activeDiningCustomers.Count < 2)
            {
                candidates.Add(DailyEventType.DiningTrash);
            }
            if (DailyEventRules.IsUnlockedOnDay(DailyEventType.MessyShelf, currentDay) &&
                activeMessyShelves.Count + activeTroublemakers.Count < 2)
            {
                candidates.Add(DailyEventType.MessyShelf);
            }
            if (DailyEventRules.IsUnlockedOnDay(DailyEventType.RainFlooding, currentDay) && !isRainStormActive && !hasTriggeredRainThisDay)
            {
                candidates.Add(DailyEventType.RainFlooding);
            }
            if (DailyEventRules.IsUnlockedOnDay(DailyEventType.Shoplifter, currentDay) && shoplifterObj == null)
            {
                candidates.Add(DailyEventType.Shoplifter);
            }
            if (DailyEventRules.IsUnlockedOnDay(DailyEventType.Arsonist, currentDay) && arsonistObj == null)
            {
                candidates.Add(DailyEventType.Arsonist);
            }

            if (candidates.Count == 0) return;

            DailyEventType chosen = candidates[Random.Range(0, candidates.Count)];
            TriggerEvent(chosen);
        }

        // =========================================================================
        // Day 2: Spill Customer (Entrance -> Drop Floor Spill -> Exit)
        // =========================================================================

        private bool SpawnSpillCustomerEvent()
        {
            if (cleanlinessController == null) return false;
            if (activeSpillCustomers.Count >= 2) return false;

            int id = nextEntityId++;
            Vector3 spawnOutside = ResolveDoorOutsideSpawnPosition();
            Vector3 rawDrop = new Vector3(
                Random.Range(-3.2f, 3.6f),
                0f,
                Random.Range(0.2f, 2.8f));
            Vector3 dropPos = cleanlinessController.ResolveClearSpillPosition(rawDrop, 1.16f, out _);

            GameObject npcRoot = SpawnAnimatedEventCustomer($"Demo_SpillCustomer_{id}", spawnOutside, out NpcCharacterAnimation anim);
            Vector3[] pathCorners = ComputeEntrancePath(spawnOutside, dropPos);

            activeSpillCustomers.Add(new ActiveSpillCustomer
            {
                Id = id,
                Phase = SpillCustomerPhase.WalkingToDrop,
                PhaseTimer = 0f,
                DropPos = dropPos,
                NpcRoot = npcRoot,
                Animation = anim,
                PathCorners = pathCorners,
                PathCornerIndex = 0
            });

            anim?.Show(NpcAnimationState.Walk);
            uiController?.AudioPlayer?.PlaySfx(StoreSfxId.StoreDoorChime);
            NotifyFeedback(
                CommandFeedbackKind.Info,
                "SPILL_CUSTOMER_ENTER",
                "[2일차 청소 이벤트] 손님이 매장으로 들어오고 있습니다...",
                playSfx: false);
            return true;
        }

        private void TickSpillCustomers(float dt)
        {
            const float WalkSpeed = 2.4f;
            for (int i = activeSpillCustomers.Count - 1; i >= 0; i--)
            {
                ActiveSpillCustomer sc = activeSpillCustomers[i];
                if (sc.NpcRoot == null)
                {
                    activeSpillCustomers.RemoveAt(i);
                    continue;
                }

                sc.PhaseTimer += dt;
                if (sc.Phase == SpillCustomerPhase.WalkingToDrop)
                {
                    sc.Animation?.Show(NpcAnimationState.Walk);
                    bool arrived = AdvanceAlongCorners(sc.NpcRoot.transform, sc.PathCorners, ref sc.PathCornerIndex, WalkSpeed, dt);
                    if (arrived || sc.PhaseTimer >= 14f)
                    {
                        cleanlinessController?.SpawnSpillAtWorldPosition(sc.NpcRoot.transform.position);
                        sc.Phase = SpillCustomerPhase.Leaving;
                        sc.PhaseTimer = 0f;
                        sc.PathCorners = ComputeExitPath(sc.NpcRoot.transform.position);
                        sc.PathCornerIndex = 0;
                    }
                }
                else
                {
                    sc.Animation?.Show(NpcAnimationState.Walk);
                    bool exited = AdvanceAlongCorners(sc.NpcRoot.transform, sc.PathCorners, ref sc.PathCornerIndex, WalkSpeed, dt);
                    if (exited || sc.PhaseTimer >= 14f)
                    {
                        Destroy(sc.NpcRoot);
                        activeSpillCustomers.RemoveAt(i);
                    }
                }
            }
        }

        // =========================================================================
        // Day 3: Cigarette Order Event (Entrance -> Counter -> Request -> Exit)
        // =========================================================================

        private bool StartCigaretteOrder()
        {
            if (cigaretteCustomerObj != null) return false;

            EnsureBackWallCigarettesBound();
            requestedCigaretteIndex = availableCigaretteBrands.Count > 0
                ? availableCigaretteBrands[Random.Range(0, availableCigaretteBrands.Count)]
                : Random.Range(0, CigaretteBrandNames.Length);
            playerHeldCigaretteIndex = -1;
            hasCigaretteOrder = false;
            cigarettePhase = CigaretteCustomerPhase.WalkingToCounter;
            cigarettePhaseTimer = 0f;
            cigaretteRemainingSeconds = DailyEventRules.ComputeEffectiveTimeLimitSeconds(cigaretteOrderLimitSeconds, isAuditorActive);

            Vector3 spawnOutside = ResolveDoorOutsideSpawnPosition();
            Vector3 counterFrontPos = SampleNavMeshOrFallback(new Vector3(-5.25f, 0f, -1.55f));
            cigaretteCustomerObj = SpawnAnimatedEventCustomer(
                "Demo_CigaretteCustomer",
                spawnOutside,
                out cigaretteCustomerAnim,
                overheadBadgeColor: CigaretteBrandColors[requestedCigaretteIndex]);

            Transform badgeTr = cigaretteCustomerObj.transform.Find("OverheadMarker");
            if (badgeTr != null)
            {
                cigaretteOverheadMarker = badgeTr.gameObject;
                cigaretteOverheadMarker.SetActive(false);
            }

            cigarettePathCorners = ComputeEntrancePath(spawnOutside, counterFrontPos);
            cigarettePathCornerIndex = 0;
            cigaretteCustomerAnim?.Show(NpcAnimationState.Walk);

            uiController?.AudioPlayer?.PlaySfx(StoreSfxId.StoreDoorChime);
            NotifyFeedback(
                CommandFeedbackKind.Info,
                "CIGARETTE_ENTER",
                "[3일차 담배 손님] 담배를 사려는 손님이 매장으로 들어와 계산대로 오고 있습니다...",
                playSfx: false);
            return true;
        }

        private void TickCigaretteOrder(float dt)
        {
            if (cigaretteCustomerObj == null) return;

            cigarettePhaseTimer += dt;
            if (cigaretteOverheadMarker != null && cigaretteOverheadMarker.activeSelf)
            {
                cigaretteOverheadMarker.transform.Rotate(0f, 90f * dt, 0f);
            }

            switch (cigarettePhase)
            {
                case CigaretteCustomerPhase.WalkingToCounter:
                {
                    cigaretteCustomerAnim?.Show(NpcAnimationState.Walk);
                    bool arrived = AdvanceAlongCorners(cigaretteCustomerObj.transform, cigarettePathCorners, ref cigarettePathCornerIndex, 2.35f, dt);
                    if (arrived || cigarettePhaseTimer >= 16f)
                    {
                        cigarettePhase = CigaretteCustomerPhase.WaitingAtCounter;
                        cigarettePhaseTimer = 0f;
                        hasCigaretteOrder = true;
                        cigaretteRemainingSeconds = DailyEventRules.ComputeEffectiveTimeLimitSeconds(cigaretteOrderLimitSeconds, isAuditorActive);

                        Vector3 pointTarget = ResolveCigarettePointTarget(requestedCigaretteIndex);
                        RotateYawToward(cigaretteCustomerObj.transform, pointTarget, 999f);
                        if (cigaretteCustomerAnim != null)
                        {
                            NpcAnimationState requestState = cigaretteCustomerAnim.CanShow(NpcAnimationState.Point)
                                ? NpcAnimationState.Point
                                : NpcAnimationState.Wait;
                            cigaretteCustomerAnim.Show(requestState, pointTarget);
                        }

                        if (cigaretteOverheadMarker != null) cigaretteOverheadMarker.SetActive(true);
                        AttachInteractCollider(cigaretteCustomerObj, DailyEventInteractKind.CigaretteCustomer, 0, new Vector3(0.95f, 1.85f, 0.95f), new Vector3(0f, 0.9f, 0f));

                        string brand = CigaretteBrandNames[requestedCigaretteIndex];
                        uiController?.AppendCustomerChatLog("손님", $"'{brand}' 담배 하나 주세요.");
                        NotifyFeedback(
                            CommandFeedbackKind.Info,
                            "CIGARETTE_ORDER",
                            $"[3일차 담배 이벤트] 손님이 '{brand}' 담배를 요청했습니다! 계산대 뒤 담배 진열대에서 [{brand}] [E] 꺼내기 → 손님 [E] 전달 ({Mathf.CeilToInt(cigaretteRemainingSeconds)}초)");
                    }
                    break;
                }

                case CigaretteCustomerPhase.WaitingAtCounter:
                {
                    cigaretteRemainingSeconds -= dt;
                    Vector3 pointTarget = ResolveCigarettePointTarget(requestedCigaretteIndex);
                    RotateYawToward(cigaretteCustomerObj.transform, pointTarget, 360f * dt);
                    if (cigaretteCustomerAnim != null)
                    {
                        NpcAnimationState requestState = cigaretteCustomerAnim.CanShow(NpcAnimationState.Point)
                            ? NpcAnimationState.Point
                            : NpcAnimationState.Wait;
                        cigaretteCustomerAnim.Show(requestState, pointTarget);
                    }

                    if (cigaretteRemainingSeconds > 0f) return;

                    string brand = requestedCigaretteIndex >= 0 && requestedCigaretteIndex < CigaretteBrandNames.Length
                        ? CigaretteBrandNames[requestedCigaretteIndex]
                        : "담배";
                    ApplyEventReputationPenalty("담배 응대 실패", cigaretteFailReputationPenalty);
                    hasCigaretteOrder = false;
                    playerHeldCigaretteIndex = -1;
                    DisableEventInteractCollider(cigaretteCustomerObj);
                    if (cigaretteOverheadMarker != null) cigaretteOverheadMarker.SetActive(false);

                    cigarettePhase = CigaretteCustomerPhase.AngryBeforeLeave;
                    cigarettePhaseTimer = 0f;
                    cigaretteCustomerAnim?.Show(NpcAnimationState.Anger, new Vector3(-5.25f, 1.35f, -3.15f));

                    uiController?.AudioPlayer?.PlaySfx(StoreSfxId.ReactionComplain);
                    NotifyFeedback(
                        CommandFeedbackKind.SystemOrMoveError,
                        "CIGARETTE_TIMEOUT",
                        $"[담배 판매 실패] '{brand}' 응대 시간 초과! 손님이 화를 내며 나갑니다. (매장 평가 하락)");
                    break;
                }

                case CigaretteCustomerPhase.ReceivingHandoff:
                {
                    const float HandoffDuration = 0.85f;
                    Vector3 handoffTarget = new Vector3(-5.25f, 1.18f, -2.05f);
                    RotateYawToward(cigaretteCustomerObj.transform, handoffTarget, 360f * dt);
                    ShowPreferredAnimation(
                        cigaretteCustomerAnim,
                        NpcAnimationState.Handoff,
                        NpcAnimationState.Wait,
                        handoffTarget,
                        Mathf.Clamp01(cigarettePhaseTimer / HandoffDuration));
                    if (cigarettePhaseTimer >= HandoffDuration)
                    {
                        BeginCigaretteCustomerExit();
                    }
                    break;
                }

                case CigaretteCustomerPhase.AngryBeforeLeave:
                {
                    if (cigarettePhaseTimer >= 1.15f)
                    {
                        BeginCigaretteCustomerExit();
                    }
                    break;
                }

                case CigaretteCustomerPhase.Leaving:
                {
                    cigaretteCustomerAnim?.Show(NpcAnimationState.Walk);
                    bool exited = AdvanceAlongCorners(cigaretteCustomerObj.transform, cigarettePathCorners, ref cigarettePathCornerIndex, 2.35f, dt);
                    if (exited || cigarettePhaseTimer >= 16f)
                    {
                        ClearCigaretteOrder();
                    }
                    break;
                }
            }
        }

        private void BeginCigaretteCustomerExit()
        {
            if (cigaretteCustomerObj == null)
            {
                ClearCigaretteOrder();
                return;
            }

            hasCigaretteOrder = false;
            playerHeldCigaretteIndex = -1;
            DisableEventInteractCollider(cigaretteCustomerObj);
            if (cigaretteOverheadMarker != null) cigaretteOverheadMarker.SetActive(false);

            cigarettePhase = CigaretteCustomerPhase.Leaving;
            cigarettePhaseTimer = 0f;
            cigarettePathCorners = ComputeExitPath(cigaretteCustomerObj.transform.position);
            cigarettePathCornerIndex = 0;
            cigaretteCustomerAnim?.Show(NpcAnimationState.Walk);
        }

        private void ClearCigaretteOrder()
        {
            hasCigaretteOrder = false;
            requestedCigaretteIndex = -1;
            playerHeldCigaretteIndex = -1;
            cigaretteRemainingSeconds = 0f;
            cigarettePhase = CigaretteCustomerPhase.None;
            cigarettePhaseTimer = 0f;
            cigarettePathCorners = null;
            cigarettePathCornerIndex = 0;
            cigaretteCustomerAnim = null;
            cigaretteOverheadMarker = null;
            if (cigaretteCustomerObj != null)
            {
                Destroy(cigaretteCustomerObj);
                cigaretteCustomerObj = null;
            }
        }

        public bool TryCompleteCigaretteByEmployee()
        {
            if (!hasCigaretteOrder) return false;
            CompleteCigaretteSale(byEmployee: true);
            return true;
        }

        private void CompleteCigaretteSale(bool byEmployee)
        {
            string brand = requestedCigaretteIndex >= 0 && requestedCigaretteIndex < CigaretteBrandNames.Length
                ? CigaretteBrandNames[requestedCigaretteIndex]
                : "담배";

            if (cigaretteCustomerObj != null && cigaretteCustomerAnim != null &&
                cigaretteCustomerAnim.CanShow(NpcAnimationState.Handoff))
            {
                hasCigaretteOrder = false;
                playerHeldCigaretteIndex = -1;
                DisableEventInteractCollider(cigaretteCustomerObj);
                if (cigaretteOverheadMarker != null) cigaretteOverheadMarker.SetActive(false);
                cigarettePhase = CigaretteCustomerPhase.ReceivingHandoff;
                cigarettePhaseTimer = 0f;
                cigaretteCustomerAnim.Show(NpcAnimationState.Handoff, new Vector3(-5.25f, 1.18f, -2.05f), 0f);
            }
            else
            {
                BeginCigaretteCustomerExit();
            }

            inventoryManager?.RecordBonusSaleWon("item_cig_demo", brand, cigaretteRewardWon);
            uiController?.AudioPlayer?.PlaySfx(StoreSfxId.CheckoutCoin);
            string actor = byEmployee ? "알바 담배 판매 완료" : "점장 담배 판매 완료";
            NotifyFeedback(
                CommandFeedbackKind.Accepted,
                "CIGARETTE_DONE",
                $"[{actor}] '{brand}' 계산 및 전달 완료! (+{cigaretteRewardWon:N0}원)");
        }

        // =========================================================================
        // Day 4-A: Dining Customer -> Dining Trash Event
        // =========================================================================

        private bool SpawnDiningCustomerEvent()
        {
            if (activeTrashes.Count + activeDiningCustomers.Count >= 3) return false;

            List<DiningSeatSlot> seats = ResolveDiningSeatSlots();
            if (seats.Count == 0) return false;

            DiningSeatSlot chosen = default;
            bool foundSeat = false;
            int startOffset = Random.Range(0, seats.Count);
            for (int i = 0; i < seats.Count; i++)
            {
                DiningSeatSlot candidate = seats[(startOffset + i) % seats.Count];
                if (!IsDiningSeatOccupied(candidate.Index))
                {
                    chosen = candidate;
                    foundSeat = true;
                    break;
                }
            }

            if (!foundSeat) return false;

            // 1단계 목적지: 실제 재고가 남아 있는 과자·라면·간편식 매대 중 하나를 선택
            (StoreItemCategory category, string objName, string shelfLabel, Vector3 fallback)[] diningShelfPool =
            {
                (StoreItemCategory.Snack, "Snack_Shelf", "스낵 매대", new Vector3(-3.25f, 0f, 2.35f)),
                (StoreItemCategory.Ramen, "Ramen_Shelf", "라면 매대", new Vector3(-0.75f, 0f, 2.35f)),
                (StoreItemCategory.FreshFood, "HotFood_Showcase", "간편식 매대", new Vector3(1.50f, 0f, -2.10f))
            };

            List<int> stockedIndices = new List<int>(diningShelfPool.Length);
            for (int s = 0; s < diningShelfPool.Length; s++)
            {
                if (inventoryManager == null || inventoryManager.HasStockInCategory(diningShelfPool[s].category))
                {
                    stockedIndices.Add(s);
                }
            }

            if (stockedIndices.Count == 0)
            {
                NotifyFeedback(
                    CommandFeedbackKind.Info,
                    "DINING_NO_STOCK",
                    "[4일차 취식 손님] 매대에 취식 가능한 상품 재고가 없어 손님이 발길을 돌렸습니다.",
                    playSfx: false);
                return false;
            }

            int id = nextEntityId++;
            Vector3 spawnPos = ResolveDoorOutsideSpawnPosition();
            GameObject npcRoot = SpawnAnimatedEventCustomer($"Demo_DiningCustomer_{id}", spawnPos, out NpcCharacterAnimation anim);

            var pickedShelf = diningShelfPool[stockedIndices[Random.Range(0, stockedIndices.Count)]];
            Vector3 shelfStandPos = ResolveShelfAislePosition(pickedShelf.objName, pickedShelf.fallback);
            Vector3 shelfLookPos = ResolveShelfCenterPosition(pickedShelf.objName, shelfStandPos + Vector3.forward);
            float counterOffsetX = (chosen.Index % 3) * 0.34f;
            Vector3 counterStandPos = SampleNavMeshOrFallback(new Vector3(-5.55f + counterOffsetX, 0f, -1.52f));

            Vector3[] pathCorners = ComputeEntrancePath(spawnPos, shelfStandPos);
            // chip(2.35s) -> drink(1.82s) -> burp(1.06s) -> 퇴장 흐름이 자연스럽게 들어가도록 7.5초 이상 확보
            float eatSeconds = Mathf.Max(7.5f, diningEatDurationSeconds);

            AudioSource eatAudio = npcRoot.AddComponent<AudioSource>();
            eatAudio.playOnAwake = false;
            eatAudio.loop = false;
            eatAudio.spatialBlend = 0.55f;
            eatAudio.minDistance = 2.8f;
            eatAudio.maxDistance = 18f;
            eatAudio.rolloffMode = AudioRolloffMode.Linear;

            activeDiningCustomers.Add(new ActiveDiningCustomer
            {
                Id = id,
                Seat = chosen,
                Phase = DiningCustomerPhase.WalkingToShelf,
                PhaseTimer = 0f,
                EatDuration = eatSeconds,
                EatAudioStage = 0,
                ShelfCategory = pickedShelf.category,
                ShelfLabel = pickedShelf.shelfLabel,
                PickedItemId = null,
                ItemLabel = "매대 상품",
                ItemPriceWon = 0,
                CheckoutCommitted = false,
                HiddenShelfVisual = null,
                ShelfStandPos = shelfStandPos,
                ShelfLookPos = shelfLookPos,
                CounterStandPos = counterStandPos,
                PickedUpItemProp = false,
                StaffCheckoutTimer = 0f,
                NpcRoot = npcRoot,
                Animation = anim,
                EatAudioSource = eatAudio,
                CarriedItemRoot = null,
                MealRoot = null,
                PathCorners = pathCorners,
                PathCornerIndex = 0,
                SeatHeightAligned = false
            });

            anim?.Show(NpcAnimationState.Walk);
            uiController?.AudioPlayer?.PlaySfx(StoreSfxId.StoreDoorChime);

            NotifyFeedback(
                CommandFeedbackKind.Info,
                "DINING_CUSTOMER",
                $"[4일차 취식 손님] 손님이 입장해 {pickedShelf.shelfLabel}에서 실제 상품을 고르러 이동합니다.");
            return true;
        }

        private bool IsDiningSeatOccupied(int seatIndex)
        {
            for (int i = 0; i < activeTrashes.Count; i++)
            {
                if (activeTrashes[i].SeatIndex == seatIndex) return true;
            }
            for (int i = 0; i < activeDiningCustomers.Count; i++)
            {
                if (activeDiningCustomers[i].Phase != DiningCustomerPhase.Leaving &&
                    activeDiningCustomers[i].Seat.Index == seatIndex)
                {
                    return true;
                }
            }
            return false;
        }

        private void TickDiningCustomers(float dt)
        {
            const float WalkSpeed = 2.35f;
            const float SelectConsiderSeconds = 1.45f;
            const float SelectTotalSeconds = 2.15f;
            const float SitDownDuration = 1.15f;
            const float StaffDiningCheckoutSeconds = 1.35f;

            bool isStaffAtCheckout = uiController != null &&
                uiController.CurrentEmployeeRole == StaffWorkRole.Checkout &&
                uiController.CurrentEmployeeMoveBadge == StaffMoveBadge.Arrived;

            for (int i = activeDiningCustomers.Count - 1; i >= 0; i--)
            {
                ActiveDiningCustomer diner = activeDiningCustomers[i];
                if (diner.NpcRoot == null)
                {
                    if (!diner.CheckoutCommitted && !string.IsNullOrEmpty(diner.PickedItemId))
                    {
                        inventoryManager?.ReturnEventPickedShelfItem(diner.PickedItemId, diner.HiddenShelfVisual);
                    }
                    if (diner.CarriedItemRoot != null) Destroy(diner.CarriedItemRoot);
                    if (diner.MealRoot != null) Destroy(diner.MealRoot);
                    activeDiningCustomers.RemoveAt(i);
                    continue;
                }

                diner.PhaseTimer += dt;

                switch (diner.Phase)
                {
                    case DiningCustomerPhase.WalkingToShelf:
                    {
                        diner.Animation?.Show(NpcAnimationState.Walk);
                        bool arrived = AdvanceAlongCorners(diner.NpcRoot.transform, diner.PathCorners, ref diner.PathCornerIndex, WalkSpeed, dt);
                        if (arrived || diner.PhaseTimer >= 16f)
                        {
                            diner.Phase = DiningCustomerPhase.SelectingItem;
                            diner.PhaseTimer = 0f;
                            diner.PickedUpItemProp = false;
                            RotateYawToward(diner.NpcRoot.transform, diner.ShelfLookPos, 999f);
                            if (diner.Animation != null)
                            {
                                NpcAnimationState browseState = diner.Animation.CanShow(NpcAnimationState.Consider)
                                    ? NpcAnimationState.Consider
                                    : NpcAnimationState.Wait;
                                diner.Animation.Show(browseState, diner.ShelfLookPos);
                            }
                        }
                        break;
                    }

                    case DiningCustomerPhase.SelectingItem:
                    {
                        RotateYawToward(diner.NpcRoot.transform, diner.ShelfLookPos, 360f * dt);
                        if (diner.PhaseTimer >= SelectConsiderSeconds && !diner.PickedUpItemProp)
                        {
                            diner.PickedUpItemProp = true;
                            if (diner.Animation != null && diner.Animation.CanShow(NpcAnimationState.Pickup))
                            {
                                diner.Animation.Show(NpcAnimationState.Pickup, diner.ShelfLookPos);
                            }

                            // 실제 매대 재고 -1 차감 + 매대 위 실제 3D 상품 비주얼을 꺼내 손에 든다.
                            string realItemId = null;
                            string realDisplayName = string.Empty;
                            int realPriceWon = 0;
                            GameObject hiddenVisual = null;
                            bool pickedFromShelf = inventoryManager != null &&
                                inventoryManager.TryPickupRealShelfProductForEvent(
                                    diner.ShelfCategory,
                                    out realItemId,
                                    out realDisplayName,
                                    out realPriceWon,
                                    out hiddenVisual);

                            if (!pickedFromShelf)
                            {
                                // 도착 직전에 품절되었거나 진상 난장판으로 재고가 0이라면 빈손 퇴장 + 패널티 기록
                                diner.PathCorners = ComputeExitPath(diner.NpcRoot.transform.position);
                                diner.PathCornerIndex = 0;
                                diner.Phase = DiningCustomerPhase.Leaving;
                                diner.PhaseTimer = 0f;
                                diner.Animation?.Show(NpcAnimationState.Walk);
                                if (inventoryManager != null)
                                {
                                    inventoryManager.RecordCustomerWalkoutWithoutStock(diner.Id, diner.ShelfCategory);
                                }
                                else
                                {
                                    NotifyFeedback(
                                        CommandFeedbackKind.Info,
                                        "DINING_OUT_OF_STOCK",
                                        $"[4일차 취식 손님] {diner.ShelfLabel} 재고가 품절되어 손님이 그냥 나갑니다.",
                                        playSfx: false);
                                }
                                break;
                            }

                            diner.PickedItemId = realItemId;
                            diner.ItemLabel = realDisplayName;
                            diner.ItemPriceWon = realPriceWon;
                            diner.HiddenShelfVisual = hiddenVisual;
                            diner.CarriedItemRoot = AttachDiningCarriedItemProp(diner.NpcRoot.transform, diner.Animation, hiddenVisual);
                            uiController?.AudioPlayer?.PlaySfx(StoreSfxId.ItemPickupOrPlace, 0.72f);
                        }

                        if (diner.PhaseTimer >= SelectTotalSeconds)
                        {
                            diner.Phase = DiningCustomerPhase.WalkingToCounter;
                            diner.PhaseTimer = 0f;
                            diner.PathCorners = ComputeNavPathCorners(diner.NpcRoot.transform.position, diner.CounterStandPos);
                            diner.PathCornerIndex = 0;
                            diner.Animation?.Show(NpcAnimationState.Walk);
                        }
                        break;
                    }

                    case DiningCustomerPhase.WalkingToCounter:
                    {
                        diner.Animation?.Show(NpcAnimationState.Walk);
                        bool arrived = AdvanceAlongCorners(diner.NpcRoot.transform, diner.PathCorners, ref diner.PathCornerIndex, WalkSpeed, dt);
                        if (arrived || diner.PhaseTimer >= 16f)
                        {
                            diner.Phase = DiningCustomerPhase.WaitingCheckout;
                            diner.PhaseTimer = 0f;
                            diner.StaffCheckoutTimer = 0f;
                            diner.CheckoutPatienceSeconds = UnityEngine.Random.Range(5f, 8f);

                            Vector3 counterLookPos = new Vector3(diner.CounterStandPos.x, 1.30f, -2.45f);
                            RotateYawToward(diner.NpcRoot.transform, counterLookPos, 999f);
                            // 일반 손님(NpcPopulationController)과 동일하게 물건을 올리고 차분히 대기(Wait) 모션 유지
                            diner.Animation?.Show(NpcAnimationState.Wait, counterLookPos);

                            AttachInteractCollider(
                                diner.NpcRoot,
                                DailyEventInteractKind.DiningCheckoutCustomer,
                                diner.Id,
                                new Vector3(0.95f, 1.85f, 0.95f),
                                new Vector3(0f, 0.9f, 0f));

                            // 결제 대기 중에는 손에 든 과자·음료를 계산대 상판 위에 반듯하게 올려둔다.
                            PlaceDiningPropOnCounter(diner);

                            NotifyFeedback(
                                CommandFeedbackKind.Info,
                                "DINING_CHECKOUT_WAIT",
                                $"[4일차 취식 손님] {diner.ItemLabel}을(를) 고르고 계산대 앞에서 결제 대기 중입니다! (계산대/손님 [E] 결제 또는 알바 계산대 배치)",
                                playSfx: false);
                        }
                        break;
                    }

                    case DiningCustomerPhase.WaitingCheckout:
                    {
                        Vector3 counterLookPos = new Vector3(diner.CounterStandPos.x, 1.30f, -2.45f);
                        RotateYawToward(diner.NpcRoot.transform, counterLookPos, 360f * dt);
                        diner.Animation?.Show(NpcAnimationState.Wait, counterLookPos);

                        if (isStaffAtCheckout)
                        {
                            diner.StaffCheckoutTimer += dt;
                            if (diner.StaffCheckoutTimer >= StaffDiningCheckoutSeconds)
                            {
                                CompleteDiningCustomerCheckout(diner, byEmployee: true);
                                break;
                            }
                        }

                        if (!diner.CheckoutCommitted &&
                            diner.CheckoutPatienceSeconds > 0f &&
                            diner.PhaseTimer >= diner.CheckoutPatienceSeconds)
                        {
                            AbandonDiningCustomerCheckout(diner);
                        }
                        break;
                    }

                    case DiningCustomerPhase.WalkingToSeat:
                    {
                        diner.Animation?.Show(NpcAnimationState.Walk);
                        bool arrived = AdvanceAlongCorners(diner.NpcRoot.transform, diner.PathCorners, ref diner.PathCornerIndex, WalkSpeed, dt);
                        if (arrived || diner.PhaseTimer >= 16f)
                        {
                            // 주황 의자(Stool_Seat) 위에 앉고 갈색 테이블(Wall_Table) 정면을 바라보도록 배치
                            float baseSeatY = Mathf.Clamp(diner.Seat.StoolTopY - 0.48f, -0.04f, 0.24f);
                            diner.NpcRoot.transform.position = new Vector3(diner.Seat.SeatPos.x, baseSeatY, diner.Seat.SeatPos.z);
                            if (diner.Seat.FacingDir.sqrMagnitude > 0.001f)
                            {
                                diner.NpcRoot.transform.rotation = Quaternion.LookRotation(diner.Seat.FacingDir, Vector3.up);
                            }

                            // 결제한 실제 매대 상품을 테이블 상판 위에 그대로 올려두고 취식한다.
                            if (diner.CarriedItemRoot != null)
                            {
                                PlaceDiningPropOnTable(diner);
                                diner.MealRoot = diner.CarriedItemRoot;
                                diner.CarriedItemRoot = null;
                            }
                            else
                            {
                                diner.MealRoot = BuildDiningMealVisual(diner.Id, diner.Seat.TableFoodPos, diner.Seat.FacingDir);
                            }

                            diner.Phase = DiningCustomerPhase.SittingDown;
                            diner.PhaseTimer = 0f;
                            diner.SeatHeightAligned = false;

                            if (diner.Animation != null && diner.Animation.CanShow(NpcAnimationState.SitDown))
                            {
                                diner.Animation.Show(NpcAnimationState.SitDown, diner.Seat.TableFoodPos + Vector3.up * 0.08f);
                            }
                            else
                            {
                                diner.Animation?.Show(NpcAnimationState.Seated, diner.Seat.TableFoodPos + Vector3.up * 0.08f);
                            }
                        }
                        break;
                    }

                    case DiningCustomerPhase.SittingDown:
                    {
                        if (diner.PhaseTimer >= SitDownDuration)
                        {
                            diner.Phase = DiningCustomerPhase.Eating;
                            diner.PhaseTimer = 0f;
                            diner.Animation?.Show(NpcAnimationState.Seated, diner.Seat.TableFoodPos + Vector3.up * 0.08f);
                        }
                        break;
                    }

                    case DiningCustomerPhase.Eating:
                    {
                        if (!diner.SeatHeightAligned && diner.PhaseTimer >= 0.12f)
                        {
                            diner.SeatHeightAligned = true;
                            AlignDiningCustomerToStool(diner.NpcRoot.transform, diner.Seat.StoolTopY);
                        }

                        // 7.5초 취식 사운드 시퀀스: chip(0.35s) -> drink(3.15s) -> burp(5.55s) -> 퇴장(7.5s)
                        if (diner.EatAudioStage == 0 && diner.PhaseTimer >= 0.35f)
                        {
                            diner.EatAudioStage = 1;
                            PlayDiningCustomerSfx(diner, StoreSfxId.DiningEatChips, 0.92f);
                        }
                        else if (diner.EatAudioStage == 1 && diner.PhaseTimer >= 3.15f)
                        {
                            diner.EatAudioStage = 2;
                            PlayDiningCustomerSfx(diner, StoreSfxId.DiningDrink, 0.92f);
                        }
                        else if (diner.EatAudioStage == 2 && diner.PhaseTimer >= 5.55f)
                        {
                            diner.EatAudioStage = 3;
                            PlayDiningCustomerSfx(diner, StoreSfxId.DiningBurp, 0.95f);
                        }

                        // 단계별(음식 먹기 -> 음료 마시기 -> 트림) 전용 모션 및 시선 연출
                        float lookOffsetY;
                        NpcAnimationState eatAnimState;
                        if (diner.PhaseTimer < 3.15f)
                        {
                            lookOffsetY = 0.05f + Mathf.Sin(diner.PhaseTimer * 5.2f) * 0.055f;
                            eatAnimState = diner.ShelfCategory == StoreItemCategory.Drink
                                ? NpcAnimationState.Drink
                                : (diner.ShelfCategory == StoreItemCategory.Ramen
                                    ? NpcAnimationState.EatBowl
                                    : NpcAnimationState.EatPlate);
                        }
                        else if (diner.PhaseTimer < 5.35f)
                        {
                            lookOffsetY = 0.24f + Mathf.Sin((diner.PhaseTimer - 3.15f) * 2.4f) * 0.05f;
                            eatAnimState = NpcAnimationState.Drink;
                        }
                        else
                        {
                            lookOffsetY = 0.14f + Mathf.Sin((diner.PhaseTimer - 5.35f) * 3.0f) * 0.04f;
                            eatAnimState = NpcAnimationState.Seated;
                        }
                        Vector3 eatLook = diner.Seat.TableFoodPos + new Vector3(0f, lookOffsetY, 0f);
                        ShowPreferredAnimation(diner.Animation, eatAnimState, NpcAnimationState.Seated, eatLook);

                        if (diner.PhaseTimer >= diner.EatDuration)
                        {
                            if (diner.EatAudioSource != null && diner.EatAudioSource.isPlaying)
                            {
                                diner.EatAudioSource.Stop();
                            }
                            if (diner.MealRoot != null)
                            {
                                Destroy(diner.MealRoot);
                                diner.MealRoot = null;
                            }

                            // 취식 완료 직후 해당 자리 갈색 테이블 상판 위에 정확히 쓰레기 남김
                            SpawnDiningTrashAtSeat(diner.Seat);

                            if (diner.Animation != null && diner.Animation.CanShow(NpcAnimationState.DiningStandUp))
                            {
                                diner.Phase = DiningCustomerPhase.StandingUp;
                                diner.PhaseTimer = 0f;
                                diner.Animation.Show(NpcAnimationState.DiningStandUp);
                            }
                            else
                            {
                                BeginDiningCustomerExit(diner);
                            }
                        }
                        break;
                    }

                    case DiningCustomerPhase.StandingUp:
                    {
                        ShowPreferredAnimation(diner.Animation, NpcAnimationState.DiningStandUp, NpcAnimationState.Idle);
                        if (diner.PhaseTimer >= 0.65f)
                        {
                            BeginDiningCustomerExit(diner);
                        }
                        break;
                    }

                    case DiningCustomerPhase.Leaving:
                    {
                        diner.Animation?.Show(NpcAnimationState.Walk);
                        bool arrived = AdvanceAlongCorners(diner.NpcRoot.transform, diner.PathCorners, ref diner.PathCornerIndex, WalkSpeed, dt);
                        if (arrived || diner.PhaseTimer >= 16f)
                        {
                            Destroy(diner.NpcRoot);
                            activeDiningCustomers.RemoveAt(i);
                        }
                        break;
                    }
                }
            }
        }

        private void AbandonDiningCustomerCheckout(ActiveDiningCustomer diner)
        {
            if (diner == null || diner.NpcRoot == null || diner.CheckoutCommitted) return;

            DisableEventInteractCollider(diner.NpcRoot);
            if (!string.IsNullOrEmpty(diner.PickedItemId))
            {
                inventoryManager?.ReturnEventPickedShelfItem(diner.PickedItemId, diner.HiddenShelfVisual);
                diner.PickedItemId = null;
                diner.HiddenShelfVisual = null;
            }
            if (diner.CarriedItemRoot != null)
            {
                Destroy(diner.CarriedItemRoot);
                diner.CarriedItemRoot = null;
            }

            float waitedSeconds = diner.PhaseTimer;
            ApplyEventReputationPenalty("계산 대기 이탈", 10f);
            uiController?.AudioPlayer?.PlaySfx(StoreSfxId.ReactionComplain);
            NotifyFeedback(
                CommandFeedbackKind.SystemOrMoveError,
                "DINING_CHECKOUT_TIMEOUT",
                $"[계산 대기 이탈] 취식 손님이 {waitedSeconds:0.#}초간 계산을 기다리다 그냥 나갔습니다! (매장 평가 하락)",
                playSfx: false);

            Vector3 currentPos = diner.NpcRoot.transform.position;
            diner.PathCorners = ComputeExitPath(currentPos);
            diner.PathCornerIndex = 0;
            diner.Phase = DiningCustomerPhase.Leaving;
            diner.PhaseTimer = 0f;
            diner.Animation?.Show(NpcAnimationState.Walk);
        }

        private void BeginDiningCustomerExit(ActiveDiningCustomer diner)
        {
            if (diner == null || diner.NpcRoot == null) return;
            Vector3 exitStart = new Vector3(diner.Seat.ApproachPos.x, 0f, diner.Seat.ApproachPos.z);
            diner.NpcRoot.transform.position = exitStart;
            diner.PathCorners = ComputeExitPath(exitStart);
            diner.PathCornerIndex = 0;
            diner.Phase = DiningCustomerPhase.Leaving;
            diner.PhaseTimer = 0f;
            diner.Animation?.Show(NpcAnimationState.Walk);
        }

        public bool TryGetWaitingDiningCheckout(out int dinerId, out string itemLabel, out int priceWon)
        {
            for (int i = 0; i < activeDiningCustomers.Count; i++)
            {
                ActiveDiningCustomer diner = activeDiningCustomers[i];
                if (diner.Phase != DiningCustomerPhase.WaitingCheckout || diner.NpcRoot == null) continue;
                dinerId = diner.Id;
                itemLabel = diner.ItemLabel;
                priceWon = diner.ItemPriceWon;
                return true;
            }

            dinerId = -1;
            itemLabel = string.Empty;
            priceWon = 0;
            return false;
        }

        public bool TryCheckoutDiningCustomerById(int dinerId, bool byEmployee)
        {
            for (int i = 0; i < activeDiningCustomers.Count; i++)
            {
                ActiveDiningCustomer diner = activeDiningCustomers[i];
                if (diner.Id != dinerId || diner.Phase != DiningCustomerPhase.WaitingCheckout) continue;
                CompleteDiningCustomerCheckout(diner, byEmployee);
                return true;
            }
            return false;
        }

        private void CompleteDiningCustomerCheckout(ActiveDiningCustomer diner, bool byEmployee)
        {
            if (diner == null || diner.Phase != DiningCustomerPhase.WaitingCheckout) return;

            DisableEventInteractCollider(diner.NpcRoot);
            diner.CheckoutCommitted = true;

            string soldName = diner.ItemLabel;
            int revenueWon = diner.ItemPriceWon;
            bool committed = inventoryManager != null &&
                !string.IsNullOrEmpty(diner.PickedItemId) &&
                inventoryManager.CommitEventPickedItemCheckout(
                    diner.PickedItemId,
                    9000 + diner.Id,
                    byEmployee,
                    out soldName,
                    out revenueWon);

            if (!committed)
            {
                inventoryManager?.RecordBonusSaleWon("item_dining_fallback", diner.ItemLabel, diner.ItemPriceWon);
                uiController?.AudioPlayer?.PlaySfx(StoreSfxId.BarcodeCheckout, 0.90f);
                uiController?.AudioPlayer?.PlaySfx(StoreSfxId.CheckoutCoin, 0.85f);
                if (byEmployee)
                {
                    NpcEmployeeAnimation empAnim = FindAnyObjectByType<NpcEmployeeAnimation>();
                    empAnim?.Play(NpcAnimationState.Checkout);
                }
            }

            // 결제 완료 후 계산대 위의 실제 매대 상품을 다시 오른손 손바닥에 쥐고 시식대로 이동한다.
            if (diner.CarriedItemRoot != null)
            {
                SnapDiningPropToRightHand(diner.CarriedItemRoot, diner.NpcRoot.transform, diner.Animation);
            }

            diner.Phase = DiningCustomerPhase.WalkingToSeat;
            diner.PhaseTimer = 0f;
            diner.PathCorners = ComputeNavPathCorners(diner.NpcRoot.transform.position, diner.Seat.ApproachPos);
            diner.PathCornerIndex = 0;
            diner.Animation?.Show(NpcAnimationState.Walk);

            string actor = byEmployee ? "알바 결제 완료" : "점장 결제 완료";
            NotifyFeedback(
                CommandFeedbackKind.Accepted,
                "DINING_CHECKOUT_DONE",
                $"[{actor}] {soldName} (+{revenueWon:N0}원) · 취식 손님이 테이블 {diner.Seat.Index + 1}번 자리로 이동합니다.",
                playSfx: false);
        }

        private GameObject AttachDiningCarriedItemProp(Transform npcRoot, NpcCharacterAnimation anim, GameObject shelfVisualSource)
        {
            GameObject prop;
            if (shelfVisualSource != null)
            {
                prop = Instantiate(shelfVisualSource);
                prop.name = $"DiningRealProduct_{shelfVisualSource.name}";
                prop.SetActive(true);
                prop.transform.SetParent(null, true);
                prop.transform.localScale = shelfVisualSource.transform.lossyScale;

                Collider[] cols = prop.GetComponentsInChildren<Collider>(true);
                for (int i = 0; i < cols.Length; i++)
                {
                    if (cols[i] != null) cols[i].enabled = false;
                }
                Rigidbody[] bodies = prop.GetComponentsInChildren<Rigidbody>(true);
                for (int i = 0; i < bodies.Length; i++)
                {
                    if (bodies[i] != null) bodies[i].isKinematic = true;
                }
            }
            else
            {
                Material snackMat = CreateLitMaterial(new Color(0.95f, 0.42f, 0.16f, 1f));
                prop = new GameObject("DiningCarriedFallbackProp");
                CreateVisualPart("SnackPack", prop.transform, new Vector3(0f, 0.068f, 0f), new Vector3(0.095f, 0.136f, 0.048f), snackMat);
            }

            SnapDiningPropToRightHand(prop, npcRoot, anim);
            return prop;
        }

        private void PlaceDiningPropOnTable(ActiveDiningCustomer diner)
        {
            if (diner == null || diner.CarriedItemRoot == null) return;

            // 취식 테이블에 내려놓고 먹을 때는 투명 포장 박스(FoodClearPackage)를 벗겨내고 알맹이 음식만 올린다.
            StripClearFoodPackageForDining(diner.CarriedItemRoot);

            Transform itemTr = diner.CarriedItemRoot.transform;
            Vector3 worldScale = itemTr.lossyScale;
            itemTr.SetParent(propsRoot, true);
            itemTr.localScale = worldScale;
            Quaternion tableRot = diner.Seat.FacingDir.sqrMagnitude > 0.001f
                ? Quaternion.LookRotation(diner.Seat.FacingDir, Vector3.up)
                : Quaternion.identity;
            itemTr.SetPositionAndRotation(diner.Seat.TableFoodPos, tableRot);

            if (TryComputeRendererBounds(diner.CarriedItemRoot, out Bounds bounds))
            {
                Vector3 alignOffset = new Vector3(
                    diner.Seat.TableFoodPos.x - bounds.center.x,
                    diner.Seat.TableFoodPos.y - bounds.min.y,
                    diner.Seat.TableFoodPos.z - bounds.center.z);
                itemTr.position += alignOffset;
            }
        }

        private static void StripClearFoodPackageForDining(GameObject propRoot)
        {
            if (propRoot == null) return;

            Renderer[] renderers = propRoot.GetComponentsInChildren<Renderer>(true);
            List<GameObject> packageObjects = null;
            int nonPackageRendererCount = 0;

            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer rend = renderers[i];
                if (rend == null) continue;

                if (IsClearFoodPackageRenderer(rend))
                {
                    if (rend.gameObject != propRoot)
                    {
                        packageObjects ??= new List<GameObject>(2);
                        packageObjects.Add(rend.gameObject);
                    }
                }
                else
                {
                    nonPackageRendererCount++;
                }
            }

            // 알맹이 음식 렌더러가 1개 이상 남아 있을 때만 투명 포장 박스를 제거한다.
            if (packageObjects == null || nonPackageRendererCount == 0) return;

            for (int i = 0; i < packageObjects.Count; i++)
            {
                GameObject pkgObj = packageObjects[i];
                if (pkgObj == null) continue;

                Renderer[] pkgRenderers = pkgObj.GetComponentsInChildren<Renderer>(true);
                for (int r = 0; r < pkgRenderers.Length; r++)
                {
                    if (pkgRenderers[r] != null) pkgRenderers[r].enabled = false;
                }
                pkgObj.SetActive(false);
                Destroy(pkgObj);
            }
        }

        private static bool IsClearFoodPackageRenderer(Renderer rend)
        {
            if (rend == null) return false;
            if (rend.gameObject.name.IndexOf("FoodClearPackage", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            Material[] mats = rend.sharedMaterials;
            if (mats == null) return false;
            for (int i = 0; i < mats.Length; i++)
            {
                Material mat = mats[i];
                if (mat != null && mat.name.IndexOf("FoodClearPackage", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        private void SnapDiningPropToRightHand(GameObject prop, Transform npcRoot, NpcCharacterAnimation anim)
        {
            if (prop == null) return;

            Transform hand = anim != null ? anim.RightHand : null;
            if (hand == null)
            {
                prop.transform.SetParent(npcRoot, false);
                prop.transform.localPosition = new Vector3(0.24f, 0.88f, 0.40f);
                prop.transform.localRotation = Quaternion.identity;
                return;
            }

            prop.transform.SetParent(null, true);
            prop.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            bool hasBounds = TryComputeRendererBounds(prop, out Bounds localBounds);
            Vector3 centerOffset = hasBounds ? localBounds.center : Vector3.zero;

            Vector3 desiredCenter;
            Quaternion desiredRot;
            if (anim != null && anim.TryGetRightHandPalmFrame(out Vector3 palmCenter, out Vector3 fingers, out Vector3 back))
            {
                float halfThickness = hasBounds ? Mathf.Min(localBounds.extents.x, localBounds.extents.z) : 0.030f;
                float palmOffset = Mathf.Clamp(halfThickness, 0.020f, 0.046f) + 0.008f;
                desiredCenter = palmCenter + fingers * 0.024f - back * palmOffset;
                desiredRot = Quaternion.LookRotation(-back, -fingers);
            }
            else
            {
                desiredCenter = hand.position;
                desiredRot = npcRoot != null ? npcRoot.rotation : hand.rotation;
            }

            prop.transform.SetPositionAndRotation(desiredCenter - desiredRot * centerOffset, desiredRot);
            prop.transform.SetParent(hand, true);
        }

        private void PlaceDiningPropOnCounter(ActiveDiningCustomer diner)
        {
            if (diner == null || diner.CarriedItemRoot == null) return;

            float counterTopY = 1.04f;
            float counterSpotZ = -2.06f;
            float counterSpotX = Mathf.Clamp(diner.CounterStandPos.x, -6.20f, -5.00f);

            if (npcPopulation != null)
            {
                Transform itemSpotWp = npcPopulation.transform.Find("Checkout_ItemSpot");
                if (itemSpotWp != null)
                {
                    counterTopY = itemSpotWp.position.y;
                    counterSpotZ = itemSpotWp.position.z;
                }
            }

            // 다른 일반 손님 결제 물건(-6.20)과 겹치지 않도록 오른쪽 여백에 배치
            if (Mathf.Abs(counterSpotX - (-6.20f)) < 0.25f)
            {
                counterSpotX = -5.75f + (diner.Seat.Index % 3) * 0.22f;
            }

            Transform itemTr = diner.CarriedItemRoot.transform;
            itemTr.SetParent(propsRoot, true);
            itemTr.SetPositionAndRotation(
                new Vector3(counterSpotX, counterTopY, counterSpotZ),
                Quaternion.Euler(0f, 180f, 0f));

            if (TryComputeRendererBounds(diner.CarriedItemRoot, out Bounds bounds))
            {
                float bottomOffset = counterTopY - bounds.min.y;
                itemTr.position += Vector3.up * bottomOffset;
            }
        }

        private static bool TryComputeRendererBounds(GameObject root, out Bounds combined)
        {
            combined = default;
            if (root == null) return false;
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(false);
            bool hasBounds = false;
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null || !r.enabled) continue;
                if (!hasBounds)
                {
                    combined = r.bounds;
                    hasBounds = true;
                }
                else
                {
                    combined.Encapsulate(r.bounds);
                }
            }
            return hasBounds;
        }

        private void PlayDiningCustomerSfx(ActiveDiningCustomer diner, StoreSfxId sfxId, float volumeScale)
        {
            if (diner == null) return;

            StoreAudioManager audioMgr = uiController != null ? uiController.AudioPlayer as StoreAudioManager : null;
            if (audioMgr == null) audioMgr = FindAnyObjectByType<StoreAudioManager>();

            AudioClip clip = audioMgr != null ? audioMgr.GetSfxClip(sfxId) : null;
            if (clip == null)
            {
                string resPath = sfxId == StoreSfxId.DiningEatChips
                    ? "Dining/SFX_DiningEatChips"
                    : (sfxId == StoreSfxId.DiningDrink ? "Dining/SFX_DiningDrink" : "Dining/SFX_DiningBurp");
                clip = Resources.Load<AudioClip>(resPath);
            }

            if (clip == null)
            {
                uiController?.AudioPlayer?.PlaySfx(sfxId, volumeScale);
                return;
            }

            float effectiveVol = audioMgr != null
                ? audioMgr.VolumeState.EffectiveSfxVolume * Mathf.Clamp01(volumeScale)
                : Mathf.Clamp01(volumeScale);
            if (effectiveVol <= 0.0001f) return;

            if (diner.EatAudioSource != null)
            {
                diner.EatAudioSource.volume = effectiveVol;
                diner.EatAudioSource.PlayOneShot(clip, 1f);
            }
            else
            {
                uiController?.AudioPlayer?.PlaySfx(sfxId, volumeScale);
            }
        }

        private GameObject BuildDiningMealVisual(int dinerId, Vector3 tableSurfacePos, Vector3 facingDir)
        {
            GameObject root = new GameObject($"Demo_DiningMeal_{dinerId}");
            root.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            root.transform.localScale = Vector3.one;

            bool spawnedMealBox = TrySpawnNormalizedTableProp(
                "Props/DiningTrash/MealPizzaBox",
                root.transform,
                new Vector3(-0.09f, 0.001f, 0.01f),
                Quaternion.Euler(0f, 10f, 0f),
                0.27f);
            bool spawnedDrinkCan = TrySpawnNormalizedTableProp(
                "Props/DiningTrash/TrashSodaCan",
                root.transform,
                new Vector3(0.16f, 0.001f, -0.02f),
                Quaternion.Euler(0f, -20f, 0f),
                0.15f);

            if (!spawnedMealBox && !spawnedDrinkCan)
            {
                Material ramenCupMat = CreateLitMaterial(new Color(0.94f, 0.30f, 0.20f, 1f));
                Material ramenLidMat = CreateLitMaterial(new Color(0.98f, 0.96f, 0.90f, 1f));
                Material drinkMat = CreateLitMaterial(new Color(0.24f, 0.64f, 0.92f, 1f));
                Material woodMat = CreateLitMaterial(new Color(0.84f, 0.72f, 0.48f, 1f));

                // 컵라면(바닥 y=0에 밀착) + 음료수 캔 + 젓가락
                CreateVisualPart("RamenCup", root.transform, new Vector3(0f, 0.065f, 0f), new Vector3(0.13f, 0.13f, 0.13f), ramenCupMat);
                CreateVisualPart("RamenRim", root.transform, new Vector3(0f, 0.135f, 0f), new Vector3(0.145f, 0.015f, 0.145f), ramenLidMat);
                CreateVisualPart("DrinkCan", root.transform, new Vector3(0.15f, 0.07f, 0.03f), new Vector3(0.07f, 0.14f, 0.07f), drinkMat);
                CreateVisualPart("Chopsticks", root.transform, new Vector3(-0.12f, 0.01f, 0.01f), new Vector3(0.02f, 0.012f, 0.21f), woodMat);
            }

            root.transform.SetParent(propsRoot, false);
            root.transform.position = tableSurfacePos;
            if (facingDir.sqrMagnitude > 0.001f)
            {
                root.transform.rotation = Quaternion.LookRotation(facingDir, Vector3.up);
            }
            return root;
        }

        private bool SpawnDiningTrashAtSeat(DiningSeatSlot seat)
        {
            if (activeTrashes.Count >= 3) return false;

            // 갈색 취식 테이블 상판(Wall_Table.bounds.max.y) 위에 정확히 밀착 배치 (겹침 없이 좌우로 자연스럽게 분산)
            Vector3 pos = seat.TableFoodPos;
            int id = nextEntityId++;
            GameObject root = new GameObject($"Demo_DiningTrash_{id}");
            root.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            root.transform.localScale = Vector3.one;

            bool spawnedBox = TrySpawnNormalizedTableProp(
                "Props/DiningTrash/TrashPizzaBox",
                root.transform,
                new Vector3(0.13f, 0.001f, 0.00f),
                Quaternion.Euler(0f, -14f + (seat.Index % 3) * 14f, 0f),
                0.28f);
            bool spawnedBottle = TrySpawnNormalizedTableProp(
                "Props/DiningTrash/TrashCrumpledBottle",
                root.transform,
                new Vector3(-0.18f, 0.001f, -0.04f),
                Quaternion.Euler(0f, 26f, 84f),
                0.20f);
            bool spawnedCan = TrySpawnNormalizedTableProp(
                (seat.Index % 2 == 0) ? "Props/DiningTrash/TrashSodaCan" : "Props/DiningTrash/TrashCrumpledCan",
                root.transform,
                new Vector3(-0.12f, 0.001f, 0.10f),
                Quaternion.Euler(0f, -42f + (seat.Index % 2) * 85f, 86f),
                0.14f);

            if (!spawnedBox && !spawnedBottle && !spawnedCan)
            {
                Material cupMat = CreateLitMaterial(new Color(0.92f, 0.90f, 0.82f, 1f));
                Material boxMat = CreateLitMaterial(new Color(0.22f, 0.72f, 0.34f, 1f));
                Material wrapperMat = CreateLitMaterial(new Color(0.88f, 0.36f, 0.22f, 1f));

                // 모든 쓰레기 파츠가 테이블 상판(localY=0) 위에 정확히 닿도록 halfHeight로 배치
                CreateVisualPartWithRotation("EmptyCup", root.transform, new Vector3(-0.11f, 0.055f, 0.02f), Quaternion.Euler(0f, 22f, 82f), new Vector3(0.10f, 0.15f, 0.10f), cupMat);
                CreateVisualPartWithRotation("BentoTray", root.transform, new Vector3(0.08f, 0.035f, -0.02f), Quaternion.Euler(0f, -14f, 0f), new Vector3(0.22f, 0.07f, 0.17f), boxMat);
                CreateVisualPartWithRotation("CrumpledWrapper", root.transform, new Vector3(-0.02f, 0.022f, 0.09f), Quaternion.Euler(12f, 38f, 8f), new Vector3(0.09f, 0.044f, 0.07f), wrapperMat);
            }

            root.transform.SetParent(propsRoot, false);
            root.transform.position = pos;
            if (seat.FacingDir.sqrMagnitude > 0.001f)
            {
                root.transform.rotation = Quaternion.LookRotation(seat.FacingDir, Vector3.up);
            }
            AttachInteractCollider(root, DailyEventInteractKind.DiningTrash, id, new Vector3(0.75f, 0.55f, 0.75f), new Vector3(0f, 0.18f, 0f));

            float grace = DailyEventRules.ComputeEffectiveTimeLimitSeconds(trashGraceSeconds, isAuditorActive);
            activeTrashes.Add(new ActiveTrashSpot
            {
                Id = id,
                SeatIndex = seat.Index,
                Position = pos,
                CleanApproachPos = seat.ApproachPos,
                Root = root,
                AgeSeconds = 0f,
                NextPenaltyAt = grace
            });

            NotifyFeedback(
                CommandFeedbackKind.Info,
                "DINING_TRASH",
                $"[4일차 취식 쓰레기] 취식을 마친 손님이 테이블에 쓰레기를 남기고 갔습니다! [E] 정리하거나 알바에게 '청소해' 지시 ({Mathf.CeilToInt(grace)}초)");
            return true;
        }

        private void TickDiningTrash(float dt)
        {
            float interval = DailyEventRules.ComputeEffectiveTimeLimitSeconds(trashPenaltyIntervalSeconds, isAuditorActive);
            for (int i = 0; i < activeTrashes.Count; i++)
            {
                ActiveTrashSpot spot = activeTrashes[i];
                spot.AgeSeconds += dt;
                if (spot.AgeSeconds < spot.NextPenaltyAt) continue;

                spot.NextPenaltyAt += interval;
                ApplyEventReputationPenalty("취식 쓰레기 방치", trashReputationPenalty);
                uiController?.AudioPlayer?.PlaySfx(StoreSfxId.ReactionComplain);
                NotifyFeedback(
                    CommandFeedbackKind.SystemOrMoveError,
                    "TRASH_PENALTY",
                    "[취식 쓰레기 방치] 테이블 쓰레기 미처리로 매장 평가가 하락했습니다!");
            }
        }

        private bool RemoveDiningTrash(int id, bool byEmployee)
        {
            for (int i = 0; i < activeTrashes.Count; i++)
            {
                if (activeTrashes[i].Id != id) continue;
                if (activeTrashes[i].Root != null) Destroy(activeTrashes[i].Root);
                activeTrashes.RemoveAt(i);
                uiController?.AudioPlayer?.PlaySfx(StoreSfxId.WorkTaskComplete);
                NotifyFeedback(
                    CommandFeedbackKind.Accepted,
                    "TRASH_CLEANED",
                    byEmployee
                        ? "[알바 정리 완료] 취식 테이블 쓰레기를 치웠습니다!"
                        : "[점장 직접 정리] 취식 테이블 쓰레기를 깨끗이 치웠습니다!");
                return true;
            }
            return false;
        }

        // =========================================================================
        // Day 4-B: Troublemaker #1 (Entrance -> Messy Shelf -> Flee Out Door)
        // =========================================================================

        private bool SpawnMessyShelfEvent()
        {
            if (activeMessyShelves.Count + activeTroublemakers.Count >= 3) return false;

            (string objName, string itemsGroupName, string label, StoreItemCategory category, Vector3 fallback)[] shelfCandidates =
            {
                ("Snack_Shelf", "Snack_Items", "스낵 매대", StoreItemCategory.Snack, new Vector3(-3.25f, 0f, 2.35f)),
                ("Ramen_Shelf", "Ramen_Items", "라면 매대", StoreItemCategory.Ramen, new Vector3(-0.75f, 0f, 2.35f)),
                ("DailyGoods_Shelf", "Daily_Items", "생활용품 매대", StoreItemCategory.Daily, new Vector3(1.75f, 0f, 2.35f))
            };

            List<int> freeIndices = new List<int>(shelfCandidates.Length);
            List<int> stockedFreeIndices = new List<int>(shelfCandidates.Length);
            for (int i = 0; i < shelfCandidates.Length; i++)
            {
                if (IsShelfBusyWithMessOrTroublemaker(shelfCandidates[i].objName)) continue;
                freeIndices.Add(i);
                if (CountActiveRealShelfItems(shelfCandidates[i].objName, shelfCandidates[i].itemsGroupName) > 0)
                {
                    stockedFreeIndices.Add(i);
                }
            }

            List<int> pickPool = stockedFreeIndices.Count > 0 ? stockedFreeIndices : freeIndices;
            if (pickPool.Count == 0) return false;

            var picked = shelfCandidates[pickPool[Random.Range(0, pickPool.Count)]];
            ResolveMessyShelfTargetSide(
                picked.objName,
                picked.itemsGroupName,
                picked.fallback,
                out Bounds shelfBounds,
                out Vector3 shelfPos,
                out Vector3 shelfLookPos,
                out Vector3 outwardDir);

            int id = nextEntityId++;
            Vector3 spawnOutside = ResolveDoorOutsideSpawnPosition();
            GameObject npcRoot = SpawnAnimatedEventCustomer(
                $"Demo_Troublemaker_{id}",
                spawnOutside,
                out NpcCharacterAnimation anim,
                TroublemakerPreferredPrefabs,
                overheadBadgeColor: new Color(0.76f, 0.24f, 0.88f, 1f));

            activeTroublemakers.Add(new ActiveTroublemaker
            {
                Id = id,
                Phase = TroublemakerPhase.WalkingToShelf,
                PhaseTimer = 0f,
                ShelfObjName = picked.objName,
                ShelfItemsGroupName = picked.itemsGroupName,
                ShelfLabel = picked.label,
                ShelfCategory = picked.category,
                ShelfPos = shelfPos,
                ShelfLookTarget = shelfLookPos,
                OutwardDir = outwardDir,
                ShelfBounds = shelfBounds,
                MessSpawned = false,
                NpcRoot = npcRoot,
                Animation = anim,
                PathCorners = ComputeEntrancePath(spawnOutside, shelfPos),
                PathCornerIndex = 0
            });

            anim?.Show(NpcAnimationState.Walk);
            uiController?.AudioPlayer?.PlaySfx(StoreSfxId.StoreDoorChime);
            NotifyFeedback(
                CommandFeedbackKind.Info,
                "TROUBLEMAKER_ENTER",
                $"[4일차 진상 손님] 수상한 진상 손님이 매장으로 들어와 {picked.label} 쪽으로 가고 있습니다!",
                playSfx: false);
            return true;
        }

        private bool IsShelfBusyWithMessOrTroublemaker(string shelfObjName)
        {
            if (string.IsNullOrEmpty(shelfObjName)) return false;

            for (int i = 0; i < activeMessyShelves.Count; i++)
            {
                if (string.Equals(activeMessyShelves[i].ShelfObjName, shelfObjName, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            for (int i = 0; i < activeTroublemakers.Count; i++)
            {
                if (string.Equals(activeTroublemakers[i].ShelfObjName, shelfObjName, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private int CountActiveRealShelfItems(string shelfObjName, string itemsGroupName)
        {
            List<GameObject> temp = new List<GameObject>();
            Bounds dummyBounds = new Bounds(Vector3.zero, Vector3.one * 20f);
            CollectRealShelfItemsForSide(shelfObjName, itemsGroupName, dummyBounds, Vector3.right, allowBothSidesFallback: true, temp);
            return temp.Count;
        }

        private void ResolveMessyShelfTargetSide(
            string shelfObjName,
            string itemsGroupName,
            Vector3 fallbackPos,
            out Bounds shelfBounds,
            out Vector3 standPos,
            out Vector3 lookPos,
            out Vector3 outwardDir)
        {
            GameObject mapRoot = GameObject.Find("ConvenienceStore_Map");
            Transform shelfTr = mapRoot != null ? mapRoot.transform.Find(shelfObjName) : null;
            if (shelfTr == null || !TryComputeRendererBounds(shelfTr.gameObject, out shelfBounds))
            {
                shelfBounds = new Bounds(new Vector3(fallbackPos.x, 0.9f, fallbackPos.z), new Vector3(0.90f, 1.80f, 3.40f));
            }

            bool runsAlongZ = shelfBounds.size.z >= shelfBounds.size.x;
            float halfDepth = runsAlongZ ? shelfBounds.extents.x : shelfBounds.extents.z;
            float standDist = halfDepth + 0.68f;

            Vector3 dirA = runsAlongZ ? Vector3.left : Vector3.back;
            Vector3 dirB = -dirA;

            Vector3 rawA = new Vector3(shelfBounds.center.x, 0f, shelfBounds.center.z) + dirA * standDist;
            Vector3 rawB = new Vector3(shelfBounds.center.x, 0f, shelfBounds.center.z) + dirB * standDist;

            bool navA = NavMesh.SamplePosition(rawA, out NavMeshHit hitA, 1.1f, NavMesh.AllAreas) &&
                        Vector3.Dot(hitA.position - shelfBounds.center, dirA) > halfDepth * 0.5f;
            bool navB = NavMesh.SamplePosition(rawB, out NavMeshHit hitB, 1.1f, NavMesh.AllAreas) &&
                        Vector3.Dot(hitB.position - shelfBounds.center, dirB) > halfDepth * 0.5f;

            List<GameObject> sideItemsA = new List<GameObject>();
            List<GameObject> sideItemsB = new List<GameObject>();
            CollectRealShelfItemsForSide(shelfObjName, itemsGroupName, shelfBounds, dirA, allowBothSidesFallback: false, sideItemsA);
            CollectRealShelfItemsForSide(shelfObjName, itemsGroupName, shelfBounds, dirB, allowBothSidesFallback: false, sideItemsB);

            bool chooseA;
            if (navA && !navB)
            {
                chooseA = true;
            }
            else if (!navA && navB)
            {
                chooseA = false;
            }
            else if (sideItemsA.Count > 0 && sideItemsB.Count == 0)
            {
                chooseA = true;
            }
            else if (sideItemsB.Count > 0 && sideItemsA.Count == 0)
            {
                chooseA = false;
            }
            else
            {
                chooseA = Random.value < 0.5f;
            }

            outwardDir = chooseA ? dirA : dirB;
            Vector3 baseStand = chooseA
                ? (navA ? hitA.position : SampleNavMeshOrFallback(rawA))
                : (navB ? hitB.position : SampleNavMeshOrFallback(rawB));

            standPos = baseStand;
            lookPos = new Vector3(shelfBounds.center.x, 1.15f, shelfBounds.center.z);
        }

        private void CollectRealShelfItemsForSide(
            string shelfObjName,
            string itemsGroupName,
            Bounds shelfBounds,
            Vector3 outwardDir,
            bool allowBothSidesFallback,
            List<GameObject> results)
        {
            results.Clear();

            GameObject sellableRoot = GameObject.Find("Store_RealSellableItems");
            Transform groupTr = sellableRoot != null && !string.IsNullOrEmpty(itemsGroupName)
                ? sellableRoot.transform.Find(itemsGroupName)
                : null;

            List<GameObject> allInGroup = new List<GameObject>();
            if (groupTr != null)
            {
                for (int i = 0; i < groupTr.childCount; i++)
                {
                    Transform child = groupTr.GetChild(i);
                    if (child == null || !child.gameObject.activeInHierarchy) continue;
                    if (child.name.StartsWith("ShelfZoneDivider", StringComparison.OrdinalIgnoreCase)) continue;
                    if (child.GetComponentInChildren<Renderer>(false) == null) continue;
                    allInGroup.Add(child.gameObject);
                }
            }
            else if (sellableRoot != null)
            {
                Bounds expanded = shelfBounds;
                expanded.Expand(new Vector3(0.45f, 0.55f, 0.45f));
                for (int g = 0; g < sellableRoot.transform.childCount; g++)
                {
                    Transform sub = sellableRoot.transform.GetChild(g);
                    if (sub == null || !sub.gameObject.activeInHierarchy) continue;
                    for (int i = 0; i < sub.childCount; i++)
                    {
                        Transform child = sub.GetChild(i);
                        if (child == null || !child.gameObject.activeInHierarchy) continue;
                        if (child.name.StartsWith("ShelfZoneDivider", StringComparison.OrdinalIgnoreCase)) continue;
                        if (TryComputeRendererBounds(child.gameObject, out Bounds itemB) && expanded.Contains(itemB.center))
                        {
                            allInGroup.Add(child.gameObject);
                        }
                    }
                }
            }

            if (allInGroup.Count == 0) return;

            for (int i = 0; i < allInGroup.Count; i++)
            {
                GameObject go = allInGroup[i];
                Vector3 pos = TryComputeRendererBounds(go, out Bounds b) ? b.center : go.transform.position;
                if (Vector3.Dot(pos - shelfBounds.center, outwardDir) >= -0.025f)
                {
                    results.Add(go);
                }
            }

            if (results.Count == 0 && allowBothSidesFallback)
            {
                results.AddRange(allInGroup);
            }
        }

        private Bounds ComputeAisleClampBounds(string shelfObjName, Bounds shelfBounds, Vector3 outwardDir, bool runsAlongZ)
        {
            Bounds floorBounds = ResolveStoreFloorBounds();
            float minX = floorBounds.min.x + 0.36f;
            float maxX = floorBounds.max.x - 0.36f;
            float minZ = floorBounds.min.z + 0.36f;
            float maxZ = floorBounds.max.z - 0.36f;

            float halfDepth = runsAlongZ ? shelfBounds.extents.x : shelfBounds.extents.z;
            float halfLength = runsAlongZ ? shelfBounds.extents.z : shelfBounds.extents.x;
            float faceCoord = runsAlongZ
                ? shelfBounds.center.x + outwardDir.x * halfDepth
                : shelfBounds.center.z + outwardDir.z * halfDepth;

            // 맞은편 매대·냉장고·카운터까지 거리를 계산해 물건이 옆 매대 안으로 파고들지 않고 통로 벽에 튕기도록 제한
            float maxClearance = 2.45f;
            GameObject mapRoot = GameObject.Find("ConvenienceStore_Map");
            if (mapRoot != null)
            {
                string[] obstacleNames =
                {
                    "Snack_Shelf", "Ramen_Shelf", "DailyGoods_Shelf",
                    "WalkIn_and_Storage", "IceCream_Freezer", "HotFood",
                    "Checkout_1", "Checkout_2", "Wall_Table"
                };

                for (int i = 0; i < obstacleNames.Length; i++)
                {
                    if (string.Equals(obstacleNames[i], shelfObjName, StringComparison.OrdinalIgnoreCase)) continue;
                    Transform obsTr = mapRoot.transform.Find(obstacleNames[i]);
                    if (obsTr == null || !TryComputeRendererBounds(obsTr.gameObject, out Bounds obsBounds)) continue;

                    // 같은 통로 Z(또는 X) 구간과 겹치는 장애물만 체크
                    bool overlapsAlong = runsAlongZ
                        ? (obsBounds.max.z >= shelfBounds.min.z - 0.5f && obsBounds.min.z <= shelfBounds.max.z + 0.5f)
                        : (obsBounds.max.x >= shelfBounds.min.x - 0.5f && obsBounds.min.x <= shelfBounds.max.x + 0.5f);
                    if (!overlapsAlong) continue;

                    float obsNearEdge;
                    if (runsAlongZ)
                    {
                        obsNearEdge = outwardDir.x > 0f ? obsBounds.min.x : obsBounds.max.x;
                        float dist = (obsNearEdge - faceCoord) * outwardDir.x;
                        if (dist > 0.45f && dist < maxClearance)
                        {
                            maxClearance = Mathf.Max(0.95f, dist - 0.16f);
                        }
                    }
                    else
                    {
                        obsNearEdge = outwardDir.z > 0f ? obsBounds.min.z : obsBounds.max.z;
                        float dist = (obsNearEdge - faceCoord) * outwardDir.z;
                        if (dist > 0.45f && dist < maxClearance)
                        {
                            maxClearance = Mathf.Max(0.95f, dist - 0.16f);
                        }
                    }
                }
            }

            if (runsAlongZ)
            {
                float a = faceCoord + outwardDir.x * 0.12f;
                float b = faceCoord + outwardDir.x * maxClearance;
                minX = Mathf.Max(minX, Mathf.Min(a, b));
                maxX = Mathf.Min(maxX, Mathf.Max(a, b));
                minZ = Mathf.Max(minZ, shelfBounds.center.z - halfLength - 1.15f);
                maxZ = Mathf.Min(maxZ, shelfBounds.center.z + halfLength + 1.15f);
            }
            else
            {
                float a = faceCoord + outwardDir.z * 0.12f;
                float b = faceCoord + outwardDir.z * maxClearance;
                minZ = Mathf.Max(minZ, Mathf.Min(a, b));
                maxZ = Mathf.Min(maxZ, Mathf.Max(a, b));
                minX = Mathf.Max(minX, shelfBounds.center.x - halfLength - 1.15f);
                maxX = Mathf.Min(maxX, shelfBounds.center.x + halfLength + 1.15f);
            }

            if (minX > maxX)
            {
                float mid = (minX + maxX) * 0.5f;
                minX = mid - 0.6f;
                maxX = mid + 0.6f;
            }
            if (minZ > maxZ)
            {
                float mid = (minZ + maxZ) * 0.5f;
                minZ = mid - 0.6f;
                maxZ = mid + 0.6f;
            }

            Bounds clamp = new Bounds();
            clamp.SetMinMax(new Vector3(minX, floorBounds.max.y, minZ), new Vector3(maxX, floorBounds.max.y + 4.0f, maxZ));
            return clamp;
        }

        private void SpawnMessyShelfThrowAt(ActiveTroublemaker tm)
        {
            int id = nextEntityId++;
            Bounds floorBounds = ResolveStoreFloorBounds();
            float floorTopY = floorBounds.max.y;
            bool runsAlongZ = tm.ShelfBounds.size.z >= tm.ShelfBounds.size.x;
            float halfDepth = runsAlongZ ? tm.ShelfBounds.extents.x : tm.ShelfBounds.extents.z;
            Vector3 alongDir = runsAlongZ ? Vector3.forward : Vector3.right;
            Vector3 outwardDir = tm.OutwardDir.sqrMagnitude > 0.01f ? tm.OutwardDir.normalized : Vector3.left;

            // 정리 완료 전까지 해당 매대 카테고리의 재고 상태를 0으로 전환해 손님 품절 이탈 로직과 일치시킨다.
            inventoryManager?.SuspendCategoryStockForMess(tm.ShelfCategory);

            Bounds aisleClampFront = ComputeAisleClampBounds(tm.ShelfObjName, tm.ShelfBounds, outwardDir, runsAlongZ);
            Bounds aisleClampBack = ComputeAisleClampBounds(tm.ShelfObjName, tm.ShelfBounds, -outwardDir, runsAlongZ);
            Vector3 gondolaFloorCenter = new Vector3(tm.ShelfBounds.center.x, floorTopY, tm.ShelfBounds.center.z);
            Vector3 approachPos = SampleNavMeshOrFallback(new Vector3(
                tm.ShelfBounds.center.x + outwardDir.x * (halfDepth + 0.72f),
                floorTopY,
                tm.ShelfBounds.center.z + outwardDir.z * (halfDepth + 0.72f)));

            GameObject root = new GameObject($"Demo_MessyShelf_{id}");
            root.transform.SetParent(propsRoot, false);
            root.transform.position = gondolaFloorCenter;

            // 재고가 0이 된 매대 전체(양면)의 실제 진열 상품을 모두 수집해 매대 위를 완전히 비우고 양쪽 통로로 휘날린다.
            List<GameObject> realItems = new List<GameObject>();
            CollectRealShelfItemsForSide(
                tm.ShelfObjName,
                tm.ShelfItemsGroupName,
                tm.ShelfBounds,
                outwardDir,
                allowBothSidesFallback: false,
                realItems);
            List<GameObject> backItems = new List<GameObject>();
            CollectRealShelfItemsForSide(
                tm.ShelfObjName,
                tm.ShelfItemsGroupName,
                tm.ShelfBounds,
                -outwardDir,
                allowBothSidesFallback: false,
                backItems);
            if (backItems.Count > 0)
            {
                HashSet<GameObject> seen = new HashSet<GameObject>(realItems);
                for (int b = 0; b < backItems.Count; b++)
                {
                    if (seen.Add(backItems[b]))
                    {
                        realItems.Add(backItems[b]);
                    }
                }
            }

            List<GameObject> hiddenOriginals = new List<GameObject>(realItems.Count);
            List<ThrownShelfItem> thrownItems = new List<ThrownShelfItem>(Mathf.Max(realItems.Count, 8));

            if (realItems.Count > 0)
            {
                bool reverseSweep = Random.value < 0.5f;
                realItems.Sort((a, b) =>
                {
                    float pa = Vector3.Dot(a.transform.position - tm.ShelfBounds.center, alongDir);
                    float pb = Vector3.Dot(b.transform.position - tm.ShelfBounds.center, alongDir);
                    return reverseSweep ? pb.CompareTo(pa) : pa.CompareTo(pb);
                });

                int count = realItems.Count;
                for (int i = 0; i < count; i++)
                {
                    GameObject orig = realItems[i];
                    if (orig == null || !orig.activeInHierarchy) continue;

                    bool hasOrigBounds = TryComputeRendererBounds(orig, out Bounds origBounds);
                    Vector3 worldCenter = hasOrigBounds ? origBounds.center : orig.transform.position;
                    Vector3 worldExt = hasOrigBounds ? origBounds.extents : new Vector3(0.08f, 0.08f, 0.08f);

                    GameObject clone = Instantiate(orig, root.transform, worldPositionStays: true);
                    clone.name = $"Thrown_{orig.name}_{i}";
                    clone.SetActive(true);

                    // 물리 충돌체·기존 상호작용 마커 제거 (통행 방해·메시콜라이더 오류 방지)
                    Collider[] cols = clone.GetComponentsInChildren<Collider>(true);
                    for (int c = 0; c < cols.Length; c++) Destroy(cols[c]);
                    Rigidbody[] bodies = clone.GetComponentsInChildren<Rigidbody>(true);
                    for (int r = 0; r < bodies.Length; r++) Destroy(bodies[r]);
                    DailyEventInteractableMarker[] markers = clone.GetComponentsInChildren<DailyEventInteractableMarker>(true);
                    for (int m = 0; m < markers.Length; m++) Destroy(markers[m]);

                    orig.SetActive(false);
                    hiddenOriginals.Add(orig);

                    Quaternion initRot = clone.transform.rotation;
                    Quaternion initRotInv = Quaternion.Inverse(initRot);
                    Vector3 pivotToCenterLocal = initRotInv * (worldCenter - clone.transform.position);
                    Vector3 lr = initRotInv * Vector3.right;
                    Vector3 lu = initRotInv * Vector3.up;
                    Vector3 lf = initRotInv * Vector3.forward;
                    Vector3 localHalfExt = new Vector3(
                        Mathf.Abs(lr.x) * worldExt.x + Mathf.Abs(lu.x) * worldExt.y + Mathf.Abs(lf.x) * worldExt.z,
                        Mathf.Abs(lr.y) * worldExt.x + Mathf.Abs(lu.y) * worldExt.y + Mathf.Abs(lf.y) * worldExt.z,
                        Mathf.Abs(lr.z) * worldExt.x + Mathf.Abs(lu.z) * worldExt.y + Mathf.Abs(lf.z) * worldExt.z);

                    bool onFacingSide = Vector3.Dot(worldCenter - tm.ShelfBounds.center, outwardDir) >= -0.02f;
                    Vector3 launchOutDir = onFacingSide ? outwardDir : -outwardDir;
                    Bounds itemClamp = onFacingSide ? aisleClampFront : aisleClampBack;

                    // 진상 손님 정면은 강하게 집어던지고, 반대편도 매대 흔들림으로 함께 통로로 쏟아지도록 산출
                    float tier01 = Mathf.InverseLerp(floorTopY + 0.35f, floorTopY + 1.65f, worldCenter.y);
                    float alongSigned = Mathf.Clamp(Vector3.Dot(worldCenter - tm.ShelfBounds.center, alongDir), -1.4f, 1.4f);
                    float outwardSpeed = onFacingSide
                        ? Random.Range(1.50f, 3.10f) + tier01 * Random.Range(0.45f, 1.15f)
                        : Random.Range(0.95f, 2.25f) + tier01 * Random.Range(0.30f, 0.85f);
                    float upSpeed = onFacingSide
                        ? Random.Range(1.70f, 3.95f) + tier01 * Random.Range(0.20f, 0.85f)
                        : Random.Range(1.10f, 2.85f) + tier01 * Random.Range(0.15f, 0.65f);
                    float alongSpeed = Random.Range(-1.90f, 1.90f) + alongSigned * Random.Range(0.20f, 0.65f);

                    Vector3 velocity = launchOutDir * outwardSpeed + Vector3.up * upSpeed + alongDir * alongSpeed;
                    Vector3 angAxis = Random.onUnitSphere;
                    if (angAxis.sqrMagnitude < 0.01f) angAxis = Vector3.right;
                    angAxis.Normalize();

                    float wave01 = count > 1 ? i / (float)(count - 1) : 0f;
                    thrownItems.Add(new ThrownShelfItem
                    {
                        OriginalObject = orig,
                        Transform = clone.transform,
                        PivotToCenterLocal = pivotToCenterLocal,
                        LocalHalfExtents = localHalfExt,
                        OriginalPosition = clone.transform.position,
                        OriginalRotation = initRot,
                        Position = clone.transform.position,
                        Rotation = initRot,
                        Velocity = velocity,
                        AngularAxis = angAxis,
                        AngularSpeedDeg = Random.Range(340f, 780f),
                        LaunchDelay = wave01 * 0.14f + Random.Range(0f, 0.025f),
                        Restitution = Random.Range(0.24f, 0.40f),
                        ClampBounds = itemClamp,
                        Launched = false,
                        Settled = false
                    });
                }
            }
            else
            {
                // 매대가 완전히 품절된 극단적 예외 상황에서도 이벤트가 끊기지 않도록 소형 폴백 물품 투척
                Material fallbackMat = CreateLitMaterial(new Color(0.92f, 0.46f, 0.16f, 1f));
                for (int i = 0; i < 6; i++)
                {
                    Vector3 startPos = tm.ShelfBounds.center
                        + outwardDir * (halfDepth + 0.05f)
                        + alongDir * Random.Range(-0.9f, 0.9f)
                        + Vector3.up * Random.Range(-0.25f, 0.55f);
                    GameObject box = CreateVisualPart($"FallbackThrown_{i}", root.transform, Vector3.zero, new Vector3(0.16f, 0.14f, 0.14f), fallbackMat);
                    box.transform.position = startPos;
                    Quaternion initFallbackRot = Random.rotation;
                    thrownItems.Add(new ThrownShelfItem
                    {
                        OriginalObject = null,
                        Transform = box.transform,
                        PivotToCenterLocal = Vector3.zero,
                        LocalHalfExtents = new Vector3(0.08f, 0.07f, 0.07f),
                        OriginalPosition = startPos,
                        OriginalRotation = Quaternion.identity,
                        Position = startPos,
                        Rotation = initFallbackRot,
                        Velocity = outwardDir * Random.Range(1.5f, 2.8f) + Vector3.up * Random.Range(1.8f, 3.2f) + alongDir * Random.Range(-1.2f, 1.2f),
                        AngularAxis = Random.onUnitSphere.normalized,
                        AngularSpeedDeg = Random.Range(320f, 680f),
                        LaunchDelay = i * 0.02f,
                        Restitution = 0.28f,
                        ClampBounds = aisleClampFront,
                        Launched = false,
                        Settled = false
                    });
                }
            }

            // 매대 양쪽 통로 어느 방향에서 다가가도 [E] 정리하기가 잡히도록 곤돌라와 양쪽 통로를 감싸는 트리거 박스 부여
            Vector3 interactBoxSize = runsAlongZ
                ? new Vector3(tm.ShelfBounds.size.x + 2.80f, 1.15f, Mathf.Max(2.30f, tm.ShelfBounds.size.z * 0.98f))
                : new Vector3(Mathf.Max(2.30f, tm.ShelfBounds.size.x * 0.98f), 1.15f, tm.ShelfBounds.size.z + 2.80f);
            AttachInteractCollider(root, DailyEventInteractKind.MessyShelf, id, interactBoxSize, new Vector3(0f, 0.52f, 0f));

            float grace = DailyEventRules.ComputeEffectiveTimeLimitSeconds(messyShelfGraceSeconds, isAuditorActive);
            activeMessyShelves.Add(new ActiveMessyShelf
            {
                Id = id,
                ShelfObjName = tm.ShelfObjName,
                ShelfLabel = tm.ShelfLabel,
                ShelfCategory = tm.ShelfCategory,
                Position = approachPos,
                Root = root,
                AgeSeconds = 0f,
                NextPenaltyAt = grace,
                FloorTopY = floorTopY,
                AisleClampBounds = aisleClampFront,
                PlayedFloorImpactSfx = false,
                StockRestored = false,
                HiddenOriginals = hiddenOriginals,
                ThrownItems = thrownItems
            });

            uiController?.AudioPlayer?.PlaySfx(StoreSfxId.ReactionComplain, 0.55f);
            PlayShelfCrashSfx(0.88f);
            NotifyFeedback(
                CommandFeedbackKind.SystemOrMoveError,
                "MESSY_SHELF",
                $"[4일차 진상 손님] 진상 손님이 {tm.ShelfLabel} 물건을 모두 집어던졌습니다! 정리 전까지 재고 0 상태입니다. [E]를 꾹 눌러 정리하거나 알바에게 '매대 정리해' 지시 ({Mathf.CeilToInt(grace)}초)");
        }

        public void SetPlayerHoldingMessyShelf(int messyShelfId, bool holding)
        {
            playerHoldingMessyShelfId = holding && messyShelfId > 0 ? messyShelfId : -1;
        }

        private void TickThrownShelfItems(ActiveMessyShelf mess, float dt)
        {
            if (mess == null || mess.ThrownItems == null || mess.ThrownItems.Count == 0) return;

            const float Gravity = -13.2f;
            float floorY = mess.FloorTopY;
            bool anyLandedThisFrame = false;

            for (int i = 0; i < mess.ThrownItems.Count; i++)
            {
                ThrownShelfItem item = mess.ThrownItems[i];
                if (item == null || item.Settled || item.Returning || item.Returned || item.Transform == null) continue;

                if (!item.Launched)
                {
                    if (mess.AgeSeconds < item.LaunchDelay) continue;
                    item.Launched = true;
                }

                Bounds clamp = item.ClampBounds.size.sqrMagnitude > 0.01f ? item.ClampBounds : mess.AisleClampBounds;

                // 포물선 중력 + 공중 회전
                item.Velocity.y += Gravity * dt;
                item.Position += item.Velocity * dt;
                if (item.AngularSpeedDeg > 1f)
                {
                    item.Rotation = Quaternion.AngleAxis(item.AngularSpeedDeg * dt, item.AngularAxis) * item.Rotation;
                }

                // 선반 슬롯에서 막 발사된 직후에는 통로 안으로 자연스럽게 빠져나올 때까지 경계 순간이동 방지
                Vector3 worldCenter = item.Position + item.Rotation * item.PivotToCenterLocal;
                if (!item.ClearedShelfFace)
                {
                    if (worldCenter.x >= clamp.min.x && worldCenter.x <= clamp.max.x &&
                        worldCenter.z >= clamp.min.z && worldCenter.z <= clamp.max.z)
                    {
                        item.ClearedShelfFace = true;
                    }
                }
                else
                {
                    if (worldCenter.x < clamp.min.x)
                    {
                        item.Position.x += clamp.min.x - worldCenter.x;
                        if (item.Velocity.x < 0f) item.Velocity.x = -item.Velocity.x * 0.36f;
                    }
                    else if (worldCenter.x > clamp.max.x)
                    {
                        item.Position.x -= worldCenter.x - clamp.max.x;
                        if (item.Velocity.x > 0f) item.Velocity.x = -item.Velocity.x * 0.36f;
                    }

                    if (worldCenter.z < clamp.min.z)
                    {
                        item.Position.z += clamp.min.z - worldCenter.z;
                        if (item.Velocity.z < 0f) item.Velocity.z = -item.Velocity.z * 0.36f;
                    }
                    else if (worldCenter.z > clamp.max.z)
                    {
                        item.Position.z -= worldCenter.z - clamp.max.z;
                        if (item.Velocity.z > 0f) item.Velocity.z = -item.Velocity.z * 0.36f;
                    }
                }

                // 회전된 OBB의 정확한 수직 반높이로 바닥 접촉·바운스 처리 (부유·파묻힘 방지)
                Vector3 wr = item.Rotation * Vector3.right;
                Vector3 wu = item.Rotation * Vector3.up;
                Vector3 wf = item.Rotation * Vector3.forward;
                float halfY = Mathf.Clamp(
                    Mathf.Abs(wr.y) * item.LocalHalfExtents.x +
                    Mathf.Abs(wu.y) * item.LocalHalfExtents.y +
                    Mathf.Abs(wf.y) * item.LocalHalfExtents.z,
                    0.015f,
                    0.26f);

                worldCenter = item.Position + item.Rotation * item.PivotToCenterLocal;
                float bottomY = worldCenter.y - halfY;
                float floorTarget = floorY + 0.003f;

                if (bottomY <= floorTarget)
                {
                    item.Position.y += floorTarget - bottomY;
                    anyLandedThisFrame = true;

                    if (item.Velocity.y < -0.55f)
                    {
                        item.Velocity.y = -item.Velocity.y * item.Restitution;
                        item.Velocity.x *= 0.66f;
                        item.Velocity.z *= 0.66f;
                        item.AngularSpeedDeg *= 0.64f;
                    }
                    else
                    {
                        item.Velocity.y = 0f;
                        float drag = Mathf.Exp(-9.5f * dt);
                        item.Velocity.x *= drag;
                        item.Velocity.z *= drag;
                        item.AngularSpeedDeg *= Mathf.Exp(-10.5f * dt);

                        float horizSq = item.Velocity.x * item.Velocity.x + item.Velocity.z * item.Velocity.z;
                        if (horizSq < 0.0025f && item.AngularSpeedDeg < 18f)
                        {
                            item.Velocity = Vector3.zero;
                            item.AngularSpeedDeg = 0f;
                            item.Settled = true;
                        }
                    }
                }

                item.Transform.SetPositionAndRotation(item.Position, item.Rotation);
            }

            if (anyLandedThisFrame && !mess.PlayedFloorImpactSfx && mess.AgeSeconds >= 0.22f)
            {
                mess.PlayedFloorImpactSfx = true;
                uiController?.AudioPlayer?.PlaySfx(StoreSfxId.ItemPickupOrPlace, 0.85f);
            }
        }

        private bool TickMessyShelfReturnAnimation(ActiveMessyShelf mess, bool isHolding, float dt)
        {
            if (mess == null) return false;
            List<ThrownShelfItem> items = mess.ThrownItems;
            int total = items != null ? items.Count : 0;

            float holdDuration = Mathf.Max(1.0f, messyShelfCleanHoldSeconds);
            if (isHolding)
            {
                if (!mess.ReturnOrderSorted && total > 1)
                {
                    mess.ReturnOrderSorted = true;
                    Camera cam = Camera.main;
                    Vector3 refPos = cam != null ? cam.transform.position : mess.Position;
                    items.Sort((a, b) =>
                    {
                        float da = (a.Position - refPos).sqrMagnitude;
                        float db = (b.Position - refPos).sqrMagnitude;
                        return da.CompareTo(db);
                    });
                }

                mess.CleanProgress01 = Mathf.Clamp01(mess.CleanProgress01 + dt / holdDuration);
            }

            if (total == 0)
            {
                return mess.CleanProgress01 >= 1f;
            }

            const float ReturnFlightSeconds = 0.38f;
            const float LaunchSpanProgress = 0.88f;
            bool allReturned = true;
            bool shouldPlayTickSfx = false;

            for (int i = 0; i < total; i++)
            {
                ThrownShelfItem item = items[i];
                if (item == null || item.Returned) continue;

                // [E] 홀드 진행도에 맞춰 바닥의 물건들을 플레이어 가까운 쪽부터 하나씩 제자리로 출발시킨다.
                if (isHolding && !item.Returning)
                {
                    float triggerProgress = total > 1
                        ? (i / (float)(total - 1)) * LaunchSpanProgress
                        : 0f;
                    if (mess.CleanProgress01 >= triggerProgress)
                    {
                        item.Launched = true;
                        item.Settled = true;
                        item.Returning = true;
                        item.ReturnProgress = 0f;
                        item.ReturnStartPosition = item.Position;
                        item.ReturnStartRotation = item.Rotation;
                        shouldPlayTickSfx = true;
                    }
                }

                if (item.Returning)
                {
                    item.ReturnProgress += dt / ReturnFlightSeconds;
                    float t = Mathf.Clamp01(item.ReturnProgress);
                    float ease = t * t * (3f - 2f * t);

                    Vector3 pos = Vector3.Lerp(item.ReturnStartPosition, item.OriginalPosition, ease);
                    pos.y += Mathf.Sin(t * Mathf.PI) * 0.34f;
                    Quaternion rot = Quaternion.Slerp(item.ReturnStartRotation, item.OriginalRotation, ease);
                    item.Position = pos;
                    item.Rotation = rot;
                    if (item.Transform != null)
                    {
                        item.Transform.SetPositionAndRotation(pos, rot);
                    }

                    if (t >= 1f)
                    {
                        item.Returning = false;
                        item.Returned = true;
                        if (item.OriginalObject != null)
                        {
                            item.OriginalObject.SetActive(true);
                        }
                        if (item.Transform != null)
                        {
                            item.Transform.gameObject.SetActive(false);
                        }
                        shouldPlayTickSfx = true;
                    }
                    else
                    {
                        allReturned = false;
                    }
                }
                else
                {
                    allReturned = false;
                }
            }

            if (shouldPlayTickSfx && Time.time >= mess.NextReturnSfxTime)
            {
                mess.NextReturnSfxTime = Time.time + 0.16f;
                uiController?.AudioPlayer?.PlaySfx(StoreSfxId.ItemPickupOrPlace, 0.42f);
            }

            return allReturned && mess.CleanProgress01 >= 1f;
        }

        private void RestoreMessyShelfOriginals(ActiveMessyShelf mess)
        {
            if (mess == null) return;
            if (mess.HiddenOriginals != null)
            {
                for (int i = 0; i < mess.HiddenOriginals.Count; i++)
                {
                    if (mess.HiddenOriginals[i] != null)
                    {
                        mess.HiddenOriginals[i].SetActive(true);
                    }
                }
                mess.HiddenOriginals.Clear();
            }

            if (!mess.StockRestored)
            {
                mess.StockRestored = true;
                inventoryManager?.RestoreCategoryStockAfterMess(mess.ShelfCategory);
            }
        }

        private void TickMessyShelves(float dt)
        {
            for (int i = activeTroublemakers.Count - 1; i >= 0; i--)
            {
                ActiveTroublemaker tm = activeTroublemakers[i];
                if (tm.NpcRoot == null)
                {
                    activeTroublemakers.RemoveAt(i);
                    continue;
                }

                tm.PhaseTimer += dt;
                switch (tm.Phase)
                {
                    case TroublemakerPhase.WalkingToShelf:
                    {
                        tm.Animation?.Show(NpcAnimationState.Walk);
                        bool arrived = AdvanceAlongCorners(tm.NpcRoot.transform, tm.PathCorners, ref tm.PathCornerIndex, 2.65f, dt);
                        if (arrived || tm.PhaseTimer >= 16f)
                        {
                            tm.Phase = TroublemakerPhase.MessingShelf;
                            tm.PhaseTimer = 0f;
                            RotateYawToward(tm.NpcRoot.transform, tm.ShelfLookTarget, 999f);
                            ShowPreferredAnimation(tm.Animation, NpcAnimationState.ShelfSweep, NpcAnimationState.Anger, tm.ShelfLookTarget, 0f);
                        }
                        break;
                    }

                    case TroublemakerPhase.MessingShelf:
                    {
                        const float sweepDuration = 1.75f;
                        RotateYawToward(tm.NpcRoot.transform, tm.ShelfLookTarget, 360f * dt);
                        ShowPreferredAnimation(
                            tm.Animation,
                            NpcAnimationState.ShelfSweep,
                            NpcAnimationState.Anger,
                            tm.ShelfLookTarget,
                            Mathf.Clamp01(tm.PhaseTimer / sweepDuration));
                        if (!tm.MessSpawned && tm.PhaseTimer >= 0.42f)
                        {
                            tm.MessSpawned = true;
                            SpawnMessyShelfThrowAt(tm);
                        }

                        if (tm.PhaseTimer >= sweepDuration)
                        {
                            tm.Phase = TroublemakerPhase.Fleeing;
                            tm.PhaseTimer = 0f;
                            tm.PathCorners = ComputeExitPath(tm.NpcRoot.transform.position);
                            tm.PathCornerIndex = 0;
                            tm.Animation?.Show(NpcAnimationState.Run);
                        }
                        break;
                    }

                    case TroublemakerPhase.Fleeing:
                    {
                        tm.Animation?.Show(NpcAnimationState.Run);
                        bool exited = AdvanceAlongCorners(tm.NpcRoot.transform, tm.PathCorners, ref tm.PathCornerIndex, 3.35f, dt);
                        if (exited || tm.PhaseTimer >= 14f)
                        {
                            Destroy(tm.NpcRoot);
                            activeTroublemakers.RemoveAt(i);
                        }
                        break;
                    }
                }
            }

            float interval = DailyEventRules.ComputeEffectiveTimeLimitSeconds(messyShelfPenaltyIntervalSeconds, isAuditorActive);
            for (int i = activeMessyShelves.Count - 1; i >= 0; i--)
            {
                ActiveMessyShelf mess = activeMessyShelves[i];
                bool isHoldingThis = playerHoldingMessyShelfId == mess.Id;
                mess.AgeSeconds += dt;
                TickThrownShelfItems(mess, dt);

                if (TickMessyShelfReturnAnimation(mess, isHoldingThis, dt))
                {
                    if (playerHoldingMessyShelfId == mess.Id) playerHoldingMessyShelfId = -1;
                    RemoveMessyShelf(mess.Id, byEmployee: false);
                    continue;
                }

                if (isHoldingThis || mess.AgeSeconds < mess.NextPenaltyAt) continue;

                mess.NextPenaltyAt += interval;
                ApplyEventReputationPenalty("매대 난장판 방치", messyShelfReputationPenalty);
                uiController?.AudioPlayer?.PlaySfx(StoreSfxId.ReactionComplain);
                NotifyFeedback(
                    CommandFeedbackKind.SystemOrMoveError,
                    "MESSY_SHELF_PENALTY",
                    $"[매대 난장판 방치] {mess.ShelfLabel} 미정리로 매장 평가가 하락했습니다!");
            }
        }

        private bool RemoveMessyShelf(int id, bool byEmployee)
        {
            for (int i = 0; i < activeMessyShelves.Count; i++)
            {
                if (activeMessyShelves[i].Id != id) continue;
                string label = activeMessyShelves[i].ShelfLabel;
                if (playerHoldingMessyShelfId == id) playerHoldingMessyShelfId = -1;
                RestoreMessyShelfOriginals(activeMessyShelves[i]);
                if (activeMessyShelves[i].Root != null) Destroy(activeMessyShelves[i].Root);
                activeMessyShelves.RemoveAt(i);
                uiController?.AudioPlayer?.PlaySfx(StoreSfxId.WorkTaskComplete);
                NotifyFeedback(
                    CommandFeedbackKind.Accepted,
                    "MESSY_SHELF_CLEANED",
                    byEmployee
                        ? $"[알바 매대 정리] 어질러진 {label}을(를) 정리했습니다!"
                        : $"[점장 직접 정리] 어질러진 {label}을(를) 다시 정돈했습니다!");
                return true;
            }
            return false;
        }

        // =========================================================================
        // Day 5: Random Rain Storm & Floor Flooding / Drain
        // =========================================================================

        private bool StartRainFloodingEvent()
        {
            EnsureStaticPropsCreated();
            isRainStormActive = true;
            hasTriggeredRainThisDay = true;
            rainStormRemainingSeconds = rainStormDurationSeconds;
            if (floodLevel01 < 0.08f)
            {
                floodLevel01 = 0.08f;
            }

            uiController?.SetWeatherRainOverride(true);
            UpdateFloodPlaneVisual(isRainingNow: true);
            NotifyFeedback(
                CommandFeedbackKind.SystemOrMoveError,
                "RAIN_FLOOD",
                "[5일차 폭우·침수] 갑작스러운 폭우로 바닥에 물이 차오릅니다! 출입문 근처 배수구에서 [E]를 꾹 눌러 배수구를 여세요!");
            return true;
        }

        public void SetPlayerHoldingDrain(bool holding)
        {
            if (!holding && isPlayerHoldingDrain && !isRainStormActive && floodLevel01 <= 0.025f)
            {
                // 배수구를 뗄 때 잔여 수위가 0~2% 수준이면 깔끔하게 0으로 정리해 바닥에 얇은 물막이 남지 않도록 한다.
                floodLevel01 = 0f;
                UpdateFloodPlaneVisual(isRainingNow: false);
            }
            isPlayerHoldingDrain = holding;
        }

        public bool IsFloorDrainOpen => isPlayerHoldingDrain || employeeDrainHoldRemaining > 0f;

        private void TickRainAndFlooding(float dt)
        {
            bool isWeatherRaining = uiController != null && uiController.IsRainWeather;

            if (isRainStormActive)
            {
                if (!isWeatherRaining)
                {
                    // 외부에서 비를 껐다면 폭우 타이머도 즉시 중단해 비 없이 침수가 오르지 않게 한다.
                    isRainStormActive = false;
                    rainStormRemainingSeconds = 0f;
                }
                else
                {
                    rainStormRemainingSeconds -= dt;
                    if (rainStormRemainingSeconds <= 0f)
                    {
                        isRainStormActive = false;
                        rainStormRemainingSeconds = 0f;
                        uiController?.SetWeatherRainOverride(false);
                        isWeatherRaining = uiController != null && uiController.IsRainWeather;
                        NotifyFeedback(
                            CommandFeedbackKind.Info,
                            "RAIN_ENDED",
                            "[폭우 종료] 비가 그쳐 침수가 멈췄습니다. 바닥에 고인 물은 배수구 [E]를 꾹 눌러 빼주세요.");
                    }
                }
            }

            if (isWeatherRaining && propsRoot == null)
            {
                EnsureStaticPropsCreated();
            }

            if (employeeDrainHoldRemaining > 0f)
            {
                employeeDrainHoldRemaining = Mathf.Max(0f, employeeDrainHoldRemaining - dt);
                if (floodLevel01 <= FloodEmptyThreshold && !isRainStormActive)
                {
                    employeeDrainHoldRemaining = 0f;
                }
            }

            bool isDrainOpen = isPlayerHoldingDrain || employeeDrainHoldRemaining > 0f;
            if (isDrainOpen != wasDrainVisuallyOpen)
            {
                wasDrainVisuallyOpen = isDrainOpen;
                uiController?.AudioPlayer?.PlaySfx(
                    isDrainOpen ? StoreSfxId.ItemPickupOrPlace : StoreSfxId.UiClick,
                    isDrainOpen ? 0.58f : 0.45f);
            }

            // 배수구 뚜껑 개폐 애니메이션 (누르는 동안 열림 -> 떼면 닫힘)
            drainOpenAnim01 = Mathf.MoveTowards(drainOpenAnim01, isDrainOpen ? 1f : 0f, dt * 5.2f);
            if (floorDrainGratePivot != null)
            {
                // +Z 경첩 기준 -Z 방향 뚜껑을 위로(+96°) 젖혀 열어 바닥 아래로 파묻히지 않고 자연스럽게 열리게 함
                floorDrainGratePivot.localRotation = Quaternion.Euler(96f * drainOpenAnim01, 0f, 0f);
            }

            // 핵심 규칙:
            // - 배수구를 열고 있는 동안: 침수 수치 감소 -> 임계치(1%) 이하 도달 시 즉시 0으로 완전히 비우고 폭우 이벤트 종료
            // - 배수구가 닫혀 있고 폭우 침수 이벤트가 진행 중일 때만: 침수 수치 증가 (배수 완료 직후 재침수 방지)
            bool isActivelyDrainingWater = false;
            if (isDrainOpen)
            {
                bool drainedByPlayer = isPlayerHoldingDrain;
                float prevFlood = floodLevel01;
                isActivelyDrainingWater = prevFlood > 0.0001f || isRainStormActive;
                float drainSpeed = Mathf.Max(0.15f, floodDrainHoldPerSecond);
                floodLevel01 = Mathf.Max(0f, floodLevel01 - drainSpeed * dt);
                if (floodLevel01 <= FloodEmptyThreshold)
                {
                    bool hadWaterOrStorm = prevFlood > 0.0001f || isRainStormActive;
                    floodLevel01 = 0f;
                    isActivelyDrainingWater = false;
                    if (hadWaterOrStorm)
                    {
                        isRainStormActive = false;
                        rainStormRemainingSeconds = 0f;
                        isPlayerHoldingDrain = false;
                        employeeDrainHoldRemaining = 0f;
                        uiController?.SetWeatherRainOverride(false);
                        isWeatherRaining = uiController != null && uiController.IsRainWeather;
                        RestoreCustomersAfterFlood();

                        uiController?.AudioPlayer?.PlaySfx(StoreSfxId.WorkTaskComplete, 0.85f);
                        NotifyFeedback(
                            CommandFeedbackKind.Accepted,
                            "DRAIN_EMPTY",
                            drainedByPlayer
                                ? "[배수 완료] 바닥의 침수 물을 모두 빼냈습니다!"
                                : "[알바 배수 완료] 알바가 바닥의 침수 물을 모두 빼냈습니다!");
                    }
                }
            }
            else if (isRainStormActive && isWeatherRaining)
            {
                float riseMult = isAuditorActive ? DailyEventRules.AuditorFloodRiseMultiplier : 1.0f;
                floodLevel01 = Mathf.Clamp01(floodLevel01 + floodRisePerSecond * riseMult * dt);
            }
            else if (!isRainStormActive && floodLevel01 <= FloodEmptyThreshold)
            {
                floodLevel01 = 0f;
            }

            UpdateDrainWaterLoopAudio(isActivelyDrainingWater, dt);
            UpdateFloodPlaneVisual(isRainStormActive && isWeatherRaining);
            EvaluateFloodCustomerBlock();

            if (customersBlockedByFlood)
            {
                floodPenaltyTickTimer += dt;
                float tickInterval = DailyEventRules.ComputeEffectiveTimeLimitSeconds(9f, isAuditorActive);
                if (floodPenaltyTickTimer >= tickInterval)
                {
                    floodPenaltyTickTimer = 0f;
                    ApplyEventReputationPenalty("침수 방치", floodReputationPenalty);
                    NotifyFeedback(
                        CommandFeedbackKind.SystemOrMoveError,
                        "FLOOD_PENALTY",
                        $"[침수 영업 중단] 수위 {Mathf.RoundToInt(floodLevel01 * 100f)}%! 손님이 들어오지 못해 매장 평가가 하락했습니다!");
                }
            }
            else
            {
                floodPenaltyTickTimer = 0f;
            }
        }

        private void EvaluateFloodCustomerBlock()
        {
            if (!customersBlockedByFlood && floodLevel01 >= floodCustomerEvictThreshold)
            {
                customersBlockedByFlood = true;
                if (npcPopulation != null)
                {
                    npcPopulation.SetCustomerTarget(0);
                }
                uiController?.AudioPlayer?.PlaySfx(StoreSfxId.ReactionRefuseOrCrisis);
                NotifyFeedback(
                    CommandFeedbackKind.SystemOrMoveError,
                    "FLOOD_EVICT",
                    "[침수 위험!] 물이 너무 차올라 손님들이 매장을 나가고 출입이 중단되었습니다! 즉시 배수구 [E]로 배수하세요!");
            }
            else if (customersBlockedByFlood && floodLevel01 <= 0.45f)
            {
                RestoreCustomersAfterFlood();
                NotifyFeedback(
                    CommandFeedbackKind.Accepted,
                    "FLOOD_RECOVERED",
                    "[배수 회복] 침수 수위가 안정되어 손님들이 다시 입장하기 시작합니다!");
            }
        }

        private void RestoreCustomersAfterFlood()
        {
            if (!customersBlockedByFlood) return;
            customersBlockedByFlood = false;
            if (npcPopulation != null && uiController != null && uiController.CurrentMode == UiScreenMode.InGame)
            {
                npcPopulation.SetDay(Mathf.Max(1, uiController.CurrentDayNumber));
            }
        }

        public bool DrainFloodWater(bool byEmployee)
        {
            if (floodLevel01 <= FloodEmptyThreshold && !isRainStormActive)
            {
                floodLevel01 = 0f;
                UpdateFloodPlaneVisual(isRainingNow: false);
                if (!byEmployee)
                {
                    NotifyFeedback(CommandFeedbackKind.Info, "DRAIN_DRY", "[배수구] 현재 바닥에 뺄 물이 없습니다.", playSfx: false);
                }
                return false;
            }

            if (byEmployee)
            {
                // 알바가 배수구에 도착하면 바닥 물이 0%로 완전히 빠질 때까지 뚜껑을 열어 연속 배수한다.
                employeeDrainHoldRemaining = Mathf.Max(employeeDrainHoldRemaining, 3.6f);
                NotifyFeedback(
                    CommandFeedbackKind.Accepted,
                    "DRAIN_EMPLOYEE_OPEN",
                    "[알바 배수 중] 알바가 배수구 뚜껑을 열어 물을 빼고 있습니다!");
                return true;
            }

            // 플레이어는 [E] 홀드로 배수구를 연다.
            isPlayerHoldingDrain = true;
            return true;
        }

        public Vector3 GetFloorDrainPosition()
        {
            EnsureStaticPropsCreated();
            return floorDrainPos;
        }

        private void UpdateFloodPlaneVisual(bool isRainingNow)
        {
            if (floodPlaneObj == null) return;
            bool visible = floodLevel01 > FloodEmptyThreshold;

            if (!visible)
            {
                if (floodPlaneRenderer != null)
                {
                    if (floodMpb == null) floodMpb = new MaterialPropertyBlock();
                    floodPlaneRenderer.GetPropertyBlock(floodMpb);
                    floodMpb.SetFloat("_FloodDepth", 0f);
                    floodMpb.SetFloat("_RainActive", 0f);
                    floodMpb.SetFloat("_DrainOpen", 0f);
                    floodPlaneRenderer.SetPropertyBlock(floodMpb);
                    if (floodPlaneRenderer.enabled)
                    {
                        floodPlaneRenderer.enabled = false;
                    }
                }
                if (floodPlaneObj.activeSelf)
                {
                    floodPlaneObj.SetActive(false);
                }
                return;
            }

            if (!floodPlaneObj.activeSelf)
            {
                floodPlaneObj.SetActive(true);
            }
            if (floodPlaneRenderer != null && !floodPlaneRenderer.enabled)
            {
                floodPlaneRenderer.enabled = true;
            }

            Vector3 pos = floodPlaneObj.transform.position;
            pos.y = Mathf.Lerp(cachedFloodFloorTopY + 0.008f, cachedFloodFloorTopY + 0.34f, floodLevel01);
            floodPlaneObj.transform.position = pos;

            if (floodPlaneRenderer != null)
            {
                if (floodMpb == null) floodMpb = new MaterialPropertyBlock();
                floodPlaneRenderer.GetPropertyBlock(floodMpb);
                floodMpb.SetFloat("_FloodDepth", floodLevel01);
                floodMpb.SetFloat("_RainActive", isRainingNow ? 1f : 0f);
                floodMpb.SetFloat("_DrainOpen", drainOpenAnim01);
                floodMpb.SetVector("_DrainPosWS", new Vector4(floorDrainPos.x, pos.y, floorDrainPos.z, 0f));
                floodPlaneRenderer.SetPropertyBlock(floodMpb);
            }
        }

        // =========================================================================
        // Day 6-A: Shoplifter Event (Entrance -> Steal At Shelf -> Flee Out Door)
        // =========================================================================

        private bool SpawnShoplifterEvent()
        {
            if (hasShoplifter) return false;
            if (shoplifterObj != null)
            {
                if (shoplifterPhase == ShoplifterPhase.Surrendered)
                {
                    ClearShoplifter();
                }
                else
                {
                    return false;
                }
            }

            (string objName, Vector3 fallback)[] shelfTargets =
            {
                ("Snack_Shelf", new Vector3(-3.25f, 0f, 2.35f)),
                ("Ramen_Shelf", new Vector3(-0.75f, 0f, 2.35f)),
                ("DailyGoods_Shelf", new Vector3(1.75f, 0f, 2.35f))
            };
            var picked = shelfTargets[Random.Range(0, shelfTargets.Length)];
            shoplifterShelfPos = ResolveShelfAislePosition(picked.objName, picked.fallback);
            shoplifterShelfLookPos = ResolveShelfCenterPosition(picked.objName, shoplifterShelfPos + Vector3.forward);

            Vector3 spawnOutside = ResolveDoorOutsideSpawnPosition();
            shoplifterObj = SpawnAnimatedEventCustomer(
                "Demo_Shoplifter_NPC",
                spawnOutside,
                out shoplifterAnim,
                ShoplifterPreferredPrefabs,
                overheadBadgeColor: new Color(0.95f, 0.14f, 0.16f, 1f));

            Transform badgeTr = shoplifterObj.transform.Find("OverheadMarker");
            if (badgeTr != null)
            {
                shoplifterOverheadMarker = badgeTr.gameObject;
                shoplifterOverheadMarker.SetActive(false);
            }

            hasShoplifter = false;
            shoplifterPhase = ShoplifterPhase.EnteringToShelf;
            shoplifterPhaseTimer = 0f;
            shoplifterRemainingSeconds = DailyEventRules.ComputeEffectiveTimeLimitSeconds(shoplifterLimitSeconds, isAuditorActive);
            shoplifterPathCorners = ComputeEntrancePath(spawnOutside, shoplifterShelfPos);
            shoplifterPathCornerIndex = 0;
            ShowPreferredAnimation(shoplifterAnim, NpcAnimationState.Sneak, NpcAnimationState.Walk);

            uiController?.AudioPlayer?.PlaySfx(StoreSfxId.StoreDoorChime);
            StopShoplifterFootstepsImmediate();
            NotifyFeedback(
                CommandFeedbackKind.Info,
                "SHOPLIFTER_ENTER",
                "[6일차 도둑 이벤트] 수상한 손님이 웅크린 채 매장으로 들어와 매대 쪽을 살피고 있습니다...",
                playSfx: false);
            return true;
        }

        private void TickShoplifter(float dt)
        {
            if (shoplifterObj == null)
            {
                hasShoplifter = false;
                shoplifterPhase = ShoplifterPhase.None;
                StopShoplifterFootstepsImmediate();
                return;
            }

            shoplifterPhaseTimer += dt;
            if (shoplifterOverheadMarker != null && shoplifterOverheadMarker.activeSelf)
            {
                shoplifterOverheadMarker.transform.Rotate(0f, 140f * dt, 0f);
            }

            switch (shoplifterPhase)
            {
                case ShoplifterPhase.EnteringToShelf:
                {
                    ShowPreferredAnimation(shoplifterAnim, NpcAnimationState.Sneak, NpcAnimationState.Walk);
                    bool arrived = AdvanceAlongCorners(shoplifterObj.transform, shoplifterPathCorners, ref shoplifterPathCornerIndex, 2.05f, dt);
                    StopShoplifterFootstepsImmediate();
                    if (arrived || shoplifterPhaseTimer >= 16f)
                    {
                        shoplifterPhase = ShoplifterPhase.Scouting;
                        shoplifterPhaseTimer = 0f;
                        RotateYawToward(shoplifterObj.transform, shoplifterShelfLookPos, 999f);
                        ShowPreferredAnimation(shoplifterAnim, NpcAnimationState.Suspicious, NpcAnimationState.Wait, shoplifterShelfLookPos, 0f);
                    }
                    break;
                }

                case ShoplifterPhase.Scouting:
                {
                    const float ScoutSeconds = 1.05f;
                    UpdateShoplifterFootstepAudio(isMoving: false, isFleeing: false, dt: dt);
                    RotateYawToward(shoplifterObj.transform, shoplifterShelfLookPos, 360f * dt);
                    ShowPreferredAnimation(
                        shoplifterAnim,
                        NpcAnimationState.Suspicious,
                        NpcAnimationState.Wait,
                        shoplifterShelfLookPos,
                        Mathf.Clamp01(shoplifterPhaseTimer / ScoutSeconds));

                    if (shoplifterPhaseTimer >= ScoutSeconds)
                    {
                        shoplifterPhase = ShoplifterPhase.Stealing;
                        shoplifterPhaseTimer = 0f;
                        hasShoplifter = true;
                        shoplifterRemainingSeconds = DailyEventRules.ComputeEffectiveTimeLimitSeconds(shoplifterLimitSeconds, isAuditorActive);

                        RotateYawToward(shoplifterObj.transform, shoplifterShelfLookPos, 999f);
                        shoplifterAnim?.Show(NpcAnimationState.Pickup, shoplifterShelfLookPos, 0f);
                        if (shoplifterOverheadMarker != null) shoplifterOverheadMarker.SetActive(true);
                        AttachInteractCollider(shoplifterObj, DailyEventInteractKind.Shoplifter, 0, new Vector3(1.1f, 1.9f, 1.1f), new Vector3(0f, 0.9f, 0f));

                        uiController?.AudioPlayer?.PlaySfx(StoreSfxId.ReactionRefuseOrCrisis);
                        NotifyFeedback(
                            CommandFeedbackKind.SystemOrMoveError,
                            "SHOPLIFTER_ALERT",
                            $"[6일차 도둑 경보!] 도둑이 물건을 훔쳐 달아나려 합니다! {Mathf.CeilToInt(shoplifterRemainingSeconds)}초 안에 도둑 [E] 검거 또는 알바에게 '도둑 잡아' 지시!");
                    }
                    break;
                }

                case ShoplifterPhase.Stealing:
                {
                    shoplifterRemainingSeconds -= dt;
                    UpdateShoplifterFootstepAudio(isMoving: false, isFleeing: false, dt: dt);
                    RotateYawToward(shoplifterObj.transform, shoplifterShelfLookPos, 360f * dt);
                    shoplifterAnim?.Show(NpcAnimationState.Pickup, shoplifterShelfLookPos, Mathf.Clamp01(shoplifterPhaseTimer / 0.95f));

                    if (shoplifterPhaseTimer >= 0.95f)
                    {
                        shoplifterPhase = ShoplifterPhase.Fleeing;
                        shoplifterPhaseTimer = 0f;
                        shoplifterPathCorners = ComputeExitPath(shoplifterObj.transform.position);
                        shoplifterPathCornerIndex = 0;
                        ShowPreferredAnimation(shoplifterAnim, NpcAnimationState.NinjaSprint, NpcAnimationState.Run);
                    }
                    break;
                }

                case ShoplifterPhase.Fleeing:
                {
                    shoplifterRemainingSeconds -= dt;
                    ShowPreferredAnimation(shoplifterAnim, NpcAnimationState.NinjaSprint, NpcAnimationState.Run);

                    float remainDist = ComputePathLength(shoplifterPathCorners, shoplifterPathCornerIndex, shoplifterObj.transform.position);
                    float desiredSpeed = remainDist / Mathf.Max(0.85f, shoplifterRemainingSeconds);
                    float fleeSpeed = Mathf.Clamp(desiredSpeed, 0.95f, 2.45f);
                    bool escapedDoor = AdvanceAlongCorners(shoplifterObj.transform, shoplifterPathCorners, ref shoplifterPathCornerIndex, fleeSpeed, dt);
                    UpdateShoplifterFootstepAudio(isMoving: !escapedDoor, isFleeing: true, dt: dt);

                    if (escapedDoor || shoplifterRemainingSeconds <= 0f)
                    {
                        ApplyEventReputationPenalty("도둑 도주", shoplifterEscapeReputationPenalty);
                        ClearShoplifter();
                        uiController?.AudioPlayer?.PlaySfx(StoreSfxId.ReactionRefuseOrCrisis);
                        NotifyFeedback(
                            CommandFeedbackKind.SystemOrMoveError,
                            "SHOPLIFTER_ESCAPED",
                            "[도둑 도주!] 도둑이 문 밖으로 달아났습니다! 매장 보안 미흡으로 평가가 하락했습니다!");
                    }
                    break;
                }

                case ShoplifterPhase.Surrendered:
                {
                    const float SurrenderSeconds = 1.45f;
                    StopShoplifterFootstepsImmediate();
                    ShowPreferredAnimation(
                        shoplifterAnim,
                        NpcAnimationState.Surrender,
                        NpcAnimationState.Wait,
                        progress: Mathf.Clamp01(shoplifterPhaseTimer / SurrenderSeconds));
                    if (shoplifterPhaseTimer >= SurrenderSeconds)
                    {
                        ClearShoplifter();
                    }
                    break;
                }
            }
        }

        public bool TryCatchShoplifter(bool byEmployee)
        {
            if (!hasShoplifter) return false;
            hasShoplifter = false;
            shoplifterRemainingSeconds = 0f;
            StopShoplifterFootstepsImmediate();
            if (shoplifterObj != null && shoplifterAnim != null && shoplifterAnim.CanShow(NpcAnimationState.Surrender))
            {
                DisableEventInteractCollider(shoplifterObj);
                if (shoplifterOverheadMarker != null) shoplifterOverheadMarker.SetActive(false);
                shoplifterPhase = ShoplifterPhase.Surrendered;
                shoplifterPhaseTimer = 0f;
                Camera cam = Camera.main;
                if (cam != null)
                {
                    RotateYawToward(shoplifterObj.transform, cam.transform.position, 999f);
                }
                shoplifterAnim.Show(NpcAnimationState.Surrender, progress: 0f);
            }
            else
            {
                ClearShoplifter();
            }
            uiController?.AudioPlayer?.PlaySfx(StoreSfxId.WorkTaskComplete);
            NotifyFeedback(
                CommandFeedbackKind.Accepted,
                "SHOPLIFTER_CAUGHT",
                byEmployee
                    ? "[알바 검거 성공!] 알바가 도둑을 제지해 양손을 들게 하고 물건을 되찾았습니다!"
                    : "[점장 검거 성공!] 도둑을 제압하고 훔친 물건을 회수했습니다!");
            return true;
        }

        public bool TryGetShoplifterPosition(out Vector3 pos)
        {
            if (hasShoplifter && shoplifterObj != null)
            {
                pos = shoplifterObj.transform.position;
                return true;
            }
            pos = Vector3.zero;
            return false;
        }

        private void ClearShoplifter()
        {
            StopShoplifterFootstepsImmediate();
            shoplifterFootstepAudioSource = null;
            hasShoplifter = false;
            shoplifterPhase = ShoplifterPhase.None;
            shoplifterPhaseTimer = 0f;
            shoplifterRemainingSeconds = 0f;
            shoplifterPathCorners = null;
            shoplifterPathCornerIndex = 0;
            shoplifterAnim = null;
            shoplifterOverheadMarker = null;
            if (shoplifterObj != null)
            {
                Destroy(shoplifterObj);
                shoplifterObj = null;
            }
        }

        // =========================================================================
        // Day 6-B: Arsonist Event (Entrance -> Threaten -> 112 Keypad / AI Call -> Police Arrest & Escort)
        // =========================================================================

        public bool TryGetArsonistPosition(out Vector3 position)
        {
            if (arsonistObj != null)
            {
                position = arsonistObj.transform.position;
                return true;
            }
            position = Vector3.zero;
            return false;
        }

        private bool SpawnArsonistEvent()
        {
            if (hasArsonist) return false;
            if (arsonistObj != null)
            {
                if (arsonistPhase == ArsonistPhase.PoliceEscortingOut)
                {
                    ClearArsonist();
                }
                else
                {
                    return false;
                }
            }

            Vector3 spawnOutside = ResolveDoorOutsideSpawnPosition();
            Vector3 threatPos = SampleNavMeshOrFallback(ResolveDoorInsidePosition() + new Vector3(-0.8f, 0f, -1.1f));

            arsonistObj = SpawnAnimatedEventCustomer(
                "Demo_Arsonist_NPC",
                spawnOutside,
                out arsonistAnim,
                ArsonistPreferredPrefabs,
                overheadBadgeColor: new Color(1.00f, 0.42f, 0.08f, 1f));

            Transform badgeTr = arsonistObj.transform.Find("OverheadMarker");
            if (badgeTr != null)
            {
                badgeTr.gameObject.SetActive(false);
            }

            hasArsonist = false;
            arsonistPhase = ArsonistPhase.EnteringStore;
            arsonistPhaseTimer = 0f;
            arsonistPourElapsed = 0f;
            arsonistNextStepIsLighter = false;
            arsonistActionAudioTimer = 0f;
            arsonistActionAudioDuration = 0f;
            StopArsonistPourAudioImmediate();
            StopArsonistLighterAudioImmediate();
            arsonistRemainingSeconds = DailyEventRules.ComputeEffectiveTimeLimitSeconds(arsonistLimitSeconds, isAuditorActive);
            arsonistPathCorners = ComputeEntrancePath(spawnOutside, threatPos);
            arsonistPathCornerIndex = 0;
            arsonistAnim?.Show(NpcAnimationState.Run);
            AttachArsonistGasCanProp();

            uiController?.AudioPlayer?.PlaySfx(StoreSfxId.StoreDoorChime);
            StartEmergencySirenLoop(targetGain: 0.34f, restart: true);
            NotifyFeedback(
                CommandFeedbackKind.SystemOrMoveError,
                "ARSONIST_ENTER",
                "[6일차 긴급!] 기름통을 든 수상한 인물이 매장 안으로 뛰어들어오고 있습니다!");
            return true;
        }

        private void TickArsonist(float dt)
        {
            bool pulseOn = CanReportArsonist && (Mathf.FloorToInt(Time.unscaledTime * 6f) % 2 == 0);
            if (emergencyPhoneBeaconRenderer != null)
            {
                emergencyPhoneBeaconRenderer.enabled = pulseOn;
            }
            UpdateEmergencyPhoneScreenVisual(pulseOn);

            if (policeOfficerObj != null)
            {
                Transform policeBadge = policeOfficerObj.transform.Find("OverheadMarker");
                if (policeBadge != null && policeBadge.gameObject.activeSelf)
                {
                    policeBadge.Rotate(0f, 110f * dt, 0f);
                }
            }

            if (arsonistObj == null)
            {
                if (policeOfficerObj != null)
                {
                    Destroy(policeOfficerObj);
                    policeOfficerObj = null;
                    ReleaseArsonistHandcuffs();
                    policeOfficerAnim = null;
                }
                hasArsonist = false;
                arsonistPhase = ArsonistPhase.None;
                StopEmergencySirenLoopImmediate();
                return;
            }

            UpdateEmergencySirenLoop(dt);

            arsonistPhaseTimer += dt;
            Transform badgeTr = arsonistObj.transform.Find("OverheadMarker");
            if (badgeTr != null && badgeTr.gameObject.activeSelf)
            {
                badgeTr.Rotate(0f, 150f * dt, 0f);
            }

            switch (arsonistPhase)
            {
                case ArsonistPhase.EnteringStore:
                {
                    arsonistAnim?.Show(NpcAnimationState.Run);
                    bool arrived = AdvanceAlongCorners(arsonistObj.transform, arsonistPathCorners, ref arsonistPathCornerIndex, 2.75f, dt);
                    UpdateArsonistGasPourVisual(pouring: false, dt: dt);
                    if (arrived || arsonistPhaseTimer >= 12f)
                    {
                        arsonistPhase = ArsonistPhase.Threatening;
                        arsonistPhaseTimer = 0f;
                        arsonistPourElapsed = 0f;
                        hasArsonist = true;
                        arsonistRemainingSeconds = DailyEventRules.ComputeEffectiveTimeLimitSeconds(arsonistLimitSeconds, isAuditorActive);

                        Vector3 counterLookPos = new Vector3(-5.2f, 0.30f, -2.0f);
                        RotateYawToward(arsonistObj.transform, counterLookPos, 999f);
                        UpdateArsonistGasPourVisual(pouring: true, dt: 0f);
                        ShowPreferredAnimation(arsonistAnim, NpcAnimationState.CleanTable, NpcAnimationState.DiscardTrash, counterLookPos, 0.50f);
                        if (badgeTr != null) badgeTr.gameObject.SetActive(true);
                        EnsureArsonistGasPuddleSpawned();

                        uiController?.AudioPlayer?.PlaySfx(StoreSfxId.ReactionRefuseOrCrisis, 0.70f);
                        BeginArsonistPourAndLighterCycle();
                        emergencySirenTargetGain = Mathf.Max(emergencySirenTargetGain, 0.42f);
                        NotifyFeedback(
                            CommandFeedbackKind.SystemOrMoveError,
                            "ARSONIST_ALERT",
                            $"[6일차 긴급! 방화범 침입] 매장에 기름을 붓고 있습니다! {Mathf.CeilToInt(arsonistRemainingSeconds)}초 안에 우측 테이블 스마트폰 [E] → 112 입력 또는 알바에게 '신고해/경찰 불러' 지시!");
                    }
                    break;
                }

                case ArsonistPhase.Threatening:
                {
                    arsonistRemainingSeconds -= dt;
                    arsonistPourElapsed += dt;

                    // 바닥 좌우로 휘발유를 뿌리는 대체 모션(CleanTable / DiscardTrash) + 기울어진 빨간 기름통·기름 줄기·확산 웅덩이 연출
                    float sway = Mathf.Sin(arsonistPourElapsed * 2.15f);
                    Vector3 baseForward = new Vector3(-5.2f, 0.25f, -2.0f) - arsonistObj.transform.position;
                    baseForward.y = 0f;
                    Vector3 forwardDir = baseForward.sqrMagnitude > 0.01f ? baseForward.normalized : Vector3.back;
                    Vector3 rightDir = Vector3.Cross(Vector3.up, forwardDir).normalized;
                    Vector3 pourTarget = arsonistObj.transform.position + forwardDir * 0.72f + rightDir * (sway * 0.42f) + Vector3.up * 0.26f;

                    RotateYawToward(arsonistObj.transform, pourTarget, 165f * dt);
                    float pourProgress = 0.44f + 0.14f * (0.5f + 0.5f * Mathf.Sin(arsonistPourElapsed * 3.1f));
                    ShowPreferredAnimation(arsonistAnim, NpcAnimationState.CleanTable, NpcAnimationState.DiscardTrash, pourTarget, pourProgress);
                    UpdateArsonistGasPourVisual(pouring: true, dt: dt);
                    TickArsonistPourAndLighterAudio(dt);

                    if (arsonistRemainingSeconds > 0f) return;

                    ClearArsonist();
                    uiController?.TriggerSpecialEnding(StoreEndingType.BadEnding3_Arsonist);
                    break;
                }

                case ArsonistPhase.PoliceResponding:
                {
                    if (policeOfficerObj == null)
                    {
                        BeginPoliceEscortOut();
                        break;
                    }

                    ShowPreferredAnimation(policeOfficerAnim, NpcAnimationState.Run, NpcAnimationState.Walk);
                    bool policeArrived = AdvanceAlongCorners(policeOfficerObj.transform, policePathCorners, ref policePathCornerIndex, 3.25f, dt);

                    Vector3 doorPos = ResolveDoorThresholdPosition();
                    if (!policePlayedDoorEnterChime)
                    {
                        Vector3 dp = policeOfficerObj.transform.position - doorPos;
                        dp.y = 0f;
                        if (dp.sqrMagnitude <= 1.35f * 1.35f)
                        {
                            policePlayedDoorEnterChime = true;
                            uiController?.AudioPlayer?.PlaySfx(StoreSfxId.StoreDoorChime, 0.90f);
                        }
                    }

                    // 방화범이 아직 문 밖에 있었다면 매장 안쪽으로 잠시 이동, 매장 안에 있으면 다가오는 경찰을 향해 움찔하며 대치
                    Vector3 toPolice = policeOfficerObj.transform.position - arsonistObj.transform.position;
                    toPolice.y = 0f;
                    float distToArsonist = toPolice.magnitude;

                    if (arsonistPathCorners != null && arsonistPathCornerIndex < arsonistPathCorners.Length &&
                        arsonistObj.transform.position.z > doorPos.z - 0.55f)
                    {
                        arsonistAnim?.Show(NpcAnimationState.Walk);
                        AdvanceAlongCorners(arsonistObj.transform, arsonistPathCorners, ref arsonistPathCornerIndex, 2.0f, dt);
                        UpdateArsonistGasPourVisual(pouring: false, dt: dt);
                    }
                    else if (distToArsonist > 3.6f)
                    {
                        arsonistPourElapsed += dt;
                        float sway = Mathf.Sin(arsonistPourElapsed * 2.15f);
                        Vector3 pourTarget = arsonistObj.transform.position + arsonistObj.transform.forward * 0.72f +
                                             arsonistObj.transform.right * (sway * 0.35f) + Vector3.up * 0.26f;
                        float pourProgress = 0.44f + 0.14f * (0.5f + 0.5f * Mathf.Sin(arsonistPourElapsed * 3.1f));
                        ShowPreferredAnimation(arsonistAnim, NpcAnimationState.CleanTable, NpcAnimationState.DiscardTrash, pourTarget, pourProgress);
                        UpdateArsonistGasPourVisual(pouring: true, dt: dt);
                        TickArsonistPourAndLighterAudio(dt);
                    }
                    else
                    {
                        Vector3 lookTarget = policeOfficerObj.transform.position + Vector3.up * 1.35f;
                        RotateYawToward(arsonistObj.transform, lookTarget, 340f * dt);
                        ShowPreferredAnimation(arsonistAnim, NpcAnimationState.Suspicious, NpcAnimationState.Warn, lookTarget, 0.5f);
                        UpdateArsonistGasPourVisual(pouring: false, dt: dt);
                        StopArsonistPourAudioImmediate();
                        StopArsonistLighterAudioImmediate();
                    }

                    if (policeArrived || distToArsonist <= 1.35f || arsonistPhaseTimer >= 10f)
                    {
                        StopArsonistPourAudioImmediate();
                        StopArsonistLighterAudioImmediate();
                        arsonistPhase = ArsonistPhase.PoliceArresting;
                        arsonistPhaseTimer = 0f;
                        policeHandcuffsSnapped = false;

                        DestroyArsonistGasCanProp();
                        if (arsonistFlameRoot != null)
                        {
                            Destroy(arsonistFlameRoot);
                            arsonistFlameRoot = null;
                        }
                        if (badgeTr != null)
                        {
                            badgeTr.gameObject.SetActive(false);
                        }

                        if (arsonistHandcuffs == null && arsonistAnim != null)
                        {
                            EnsureStaticPropsCreated();
                            arsonistHandcuffs = new EscortHandcuffs(propsRoot != null ? propsRoot : transform, arsonistAnim);
                            arsonistHandcuffs.SetVisible(false);
                        }

                        uiController?.AudioPlayer?.PlaySfx(StoreSfxId.WorkTaskComplete, 0.95f);
                        emergencySirenTargetGain = 0.32f;
                        NotifyFeedback(
                            CommandFeedbackKind.Accepted,
                            "POLICE_ARREST",
                            "[경찰 검거!] 출동한 경찰관이 방화범을 제압해 수갑을 채웁니다!");
                    }
                    break;
                }

                case ArsonistPhase.PoliceArresting:
                {
                    if (policeOfficerObj == null)
                    {
                        BeginPoliceEscortOut();
                        break;
                    }

                    Vector3 arsonistPos = arsonistObj.transform.position;
                    Vector3 policePos = policeOfficerObj.transform.position;
                    Vector3 arsonistHead = arsonistPos + Vector3.up * 1.35f;
                    Vector3 policeHead = policePos + Vector3.up * 1.35f;

                    RotateYawToward(policeOfficerObj.transform, arsonistHead, 420f * dt);
                    RotateYawToward(arsonistObj.transform, policeHead, 420f * dt);

                    if (arsonistPhaseTimer < PoliceCuffStartSeconds)
                    {
                        // 1단계: 경찰 제지 제스처(StopGesture) + 방화범 양손 항복(Surrender)
                        float p = Mathf.Clamp01(arsonistPhaseTimer / PoliceCuffStartSeconds);
                        ShowPreferredAnimation(policeOfficerAnim, NpcAnimationState.StopGesture, NpcAnimationState.Warn, arsonistHead, Mathf.Min(p, 0.62f));
                        ShowPreferredAnimation(arsonistAnim, NpcAnimationState.Surrender, NpcAnimationState.Wait, policeHead, p);
                    }
                    else
                    {
                        // 2단계: 경찰이 한 걸음 다가가 방화범 양손목에 수갑 채우기 (CuffedIdle + Handoff + EscortHandcuffs)
                        Vector3 toPolice = policePos - arsonistPos;
                        toPolice.y = 0f;
                        float dist = toPolice.magnitude;
                        if (dist > 0.78f && toPolice.sqrMagnitude > 0.001f)
                        {
                            Vector3 stepDir = -toPolice.normalized;
                            float moveDist = Mathf.Min(dist - 0.74f, 1.45f * dt);
                            policeOfficerObj.transform.position = new Vector3(
                                policePos.x + stepDir.x * moveDist,
                                0f,
                                policePos.z + stepDir.z * moveDist);
                        }

                        float cuffT = Mathf.Clamp01((arsonistPhaseTimer - PoliceCuffStartSeconds) / (PoliceArrestDurationSeconds - PoliceCuffStartSeconds));
                        Vector3 wristContact = arsonistPos + arsonistObj.transform.forward * 0.24f + Vector3.up * 1.00f;
                        ShowPreferredAnimation(arsonistAnim, NpcAnimationState.CuffedIdle, NpcAnimationState.Wait, policeHead, cuffT);
                        ShowPreferredAnimation(policeOfficerAnim, NpcAnimationState.Handoff, NpcAnimationState.StopGesture, wristContact, cuffT);

                        if (!policeHandcuffsSnapped && arsonistPhaseTimer >= PoliceCuffSnapSeconds)
                        {
                            policeHandcuffsSnapped = true;
                            arsonistHandcuffs?.SetVisible(true);
                            uiController?.AudioPlayer?.PlaySfx(StoreSfxId.CheckoutClick, 0.85f);
                        }
                    }

                    if (arsonistPhaseTimer >= PoliceArrestDurationSeconds)
                    {
                        if (!policeHandcuffsSnapped)
                        {
                            policeHandcuffsSnapped = true;
                            arsonistHandcuffs?.SetVisible(true);
                        }
                        BeginPoliceEscortOut();
                    }
                    break;
                }

                case ArsonistPhase.PoliceEscortingOut:
                {
                    // 수갑을 찬 상태로 연행 보행(EscortedWalk)
                    ShowPreferredAnimation(arsonistAnim, NpcAnimationState.EscortedWalk, NpcAnimationState.Walk, progress: 1f);
                    bool arsonistExited = AdvanceAlongCorners(arsonistObj.transform, arsonistPathCorners, ref arsonistPathCornerIndex, 1.65f, dt);

                    bool policeExited = true;
                    if (policeOfficerObj != null)
                    {
                        Vector3 diff = arsonistObj.transform.position - policeOfficerObj.transform.position;
                        diff.y = 0f;
                        float followDist = diff.magnitude;

                        if (arsonistPhaseTimer >= 0.35f || followDist >= 1.05f || arsonistExited)
                        {
                            float escortSpeed = arsonistExited
                                ? 1.85f
                                : (followDist < 0.82f ? 1.35f : (followDist > 1.30f ? 1.95f : 1.65f));
                            ShowPreferredAnimation(policeOfficerAnim, NpcAnimationState.Walk, NpcAnimationState.Wait);
                            policeExited = AdvanceAlongCorners(policeOfficerObj.transform, policePathCorners, ref policePathCornerIndex, escortSpeed, dt);
                        }
                        else
                        {
                            Vector3 arsonistHead = arsonistObj.transform.position + Vector3.up * 1.35f;
                            RotateYawToward(policeOfficerObj.transform, arsonistHead, 360f * dt);
                            ShowPreferredAnimation(policeOfficerAnim, NpcAnimationState.Point, NpcAnimationState.Wait, arsonistHead, 0.65f);
                            policeExited = false;
                        }
                    }

                    if (!policePlayedDoorExitChime)
                    {
                        Vector3 doorPos = ResolveDoorThresholdPosition();
                        Vector3 da = arsonistObj.transform.position - doorPos;
                        da.y = 0f;
                        if (da.sqrMagnitude <= 1.25f * 1.25f)
                        {
                            policePlayedDoorExitChime = true;
                            uiController?.AudioPlayer?.PlaySfx(StoreSfxId.StoreDoorChime, 0.85f);
                        }
                    }

                    if ((arsonistExited && policeExited) || arsonistPhaseTimer >= 14f)
                    {
                        ClearArsonist();
                        NotifyFeedback(
                            CommandFeedbackKind.Accepted,
                            "POLICE_ESCORT_DONE",
                            "[연행 완료] 경찰관이 방화범을 매장 밖으로 완전히 연행했습니다.",
                            playSfx: false);
                    }
                    break;
                }
            }
        }

        private void BeginPoliceEscortOut()
        {
            if (arsonistObj == null)
            {
                ClearArsonist();
                return;
            }

            arsonistPhase = ArsonistPhase.PoliceEscortingOut;
            arsonistPhaseTimer = 0f;
            emergencySirenTargetGain = 0.20f;
            policePlayedDoorExitChime = false;
            arsonistPathCorners = ComputeExitPath(arsonistObj.transform.position);
            arsonistPathCornerIndex = 0;

            if (policeOfficerObj != null)
            {
                policePathCorners = ComputeExitPath(policeOfficerObj.transform.position);
                policePathCornerIndex = 0;
            }
        }

        private GameObject SpawnPoliceOfficerNpc(Vector3 position, out NpcCharacterAnimation anim)
        {
            anim = null;
            EnsureStaticPropsCreated();
            NpcCharacterRoster roster = ResolveCharacterRoster();
            if (roster != null)
            {
                GameObject root = new GameObject("Demo_PoliceOfficer_NPC");
                root.transform.SetParent(propsRoot, false);
                root.transform.position = position;

                if (roster.HasSpecialRole(NpcSpecialRole.Police))
                {
                    anim = roster.ApplySpecial(root.transform, null, NpcSpecialRole.Police);
                }
                if (anim == null)
                {
                    anim = TrySpawnPreferredRosterPrefab(roster, root.transform, PolicePreferredPrefabs);
                }
                if (anim != null)
                {
                    DisableImportedNpcBehaviours(root);
                    CreateOverheadBadge(root.transform, new Color(0.16f, 0.50f, 0.98f, 1f));
                    return root;
                }
                Destroy(root);
            }

            return BuildDemoNpcVisual(
                "Demo_PoliceOfficer_NPC",
                position,
                new Color(0.10f, 0.20f, 0.44f, 1f),
                new Color(0.24f, 0.62f, 1.00f, 1f),
                addWarningBeacon: true);
        }

        private void AttachArsonistGasCanProp()
        {
            DestroyArsonistGasCanProp();
            if (arsonistObj == null) return;

            EnsureStaticPropsCreated();
            arsonistGasPouringActive = false;

            // 손잡이(CanHandle) 중심을 로컬 원점(0,0,0)으로 맞춰 회전·기울기 시에도 손바닥에 정확히 밀착되게 구성
            arsonistGasCanRoot = new GameObject("Arsonist_GasCan");
            arsonistGasCanRoot.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            arsonistGasCanRoot.transform.localScale = Vector3.one;

            Material streamMat = CreateLitMaterial(new Color(0.92f, 0.68f, 0.18f, 0.85f));
            Vector3 spoutTipLocalPos = new Vector3(0f, 0.022f, 0.098f);

            GameObject gasCanPrefab = Resources.Load<GameObject>("Tools/GasCan/GasCan");
            if (gasCanPrefab != null)
            {
                GameObject model = Instantiate(gasCanPrefab, arsonistGasCanRoot.transform, false);
                model.name = "GasCanAsset";

                Collider[] cols = model.GetComponentsInChildren<Collider>(true);
                for (int i = 0; i < cols.Length; i++)
                {
                    if (cols[i] != null) Destroy(cols[i]);
                }

                Rigidbody[] rbs = model.GetComponentsInChildren<Rigidbody>(true);
                for (int i = 0; i < rbs.Length; i++)
                {
                    if (rbs[i] != null) Destroy(rbs[i]);
                }

                if (TryComputeCombinedRendererBounds(model, out Bounds rawBounds) && rawBounds.size.y > 0.001f)
                {
                    const float targetHeight = 0.36f;
                    float scaleFactor = targetHeight / rawBounds.size.y;
                    model.transform.localScale *= scaleFactor;

                    if (TryComputeCombinedRendererBounds(model, out Bounds scaledBounds))
                    {
                        // SA_GasCan_01: 상단 손잡이 바(높이 약 96.5%, 뒤쪽에서 약 30% 위치)를 로컬 원점(손바닥 중심)에 정렬
                        Vector3 handleCenter = new Vector3(
                            scaledBounds.center.x,
                            scaledBounds.min.y + scaledBounds.size.y * 0.965f,
                            scaledBounds.min.z + scaledBounds.size.z * 0.30f);
                        model.transform.localPosition -= handleCenter;

                        if (TryComputeCombinedRendererBounds(model, out Bounds alignedBounds))
                        {
                            // 전방(+Z)으로 돌출된 주입구 노즐 끝단
                            spoutTipLocalPos = new Vector3(
                                alignedBounds.center.x,
                                alignedBounds.min.y + alignedBounds.size.y * 0.96f,
                                alignedBounds.max.z);
                        }
                    }
                }
            }
            else
            {
                Material redCanMat = CreateLitMaterial(new Color(0.84f, 0.11f, 0.10f, 1f));
                Material metalMat = CreateLitMaterial(new Color(0.24f, 0.26f, 0.30f, 1f));
                Material hazardYellowMat = CreateLitMaterial(new Color(0.96f, 0.78f, 0.12f, 1f));

                // 손잡이 가로바(원점) + 양쪽 연결 기둥 + 아래로 매달린 빨간 휘발유통 본체 + 노란 위험 띠 + 주입구 노즐
                CreateVisualPartWithRotation("CanHandleGrip", arsonistGasCanRoot.transform, Vector3.zero, Quaternion.identity, new Vector3(0.026f, 0.026f, 0.115f), redCanMat);
                CreateVisualPartWithRotation("CanHandlePostF", arsonistGasCanRoot.transform, new Vector3(0f, -0.024f, 0.048f), Quaternion.identity, new Vector3(0.026f, 0.044f, 0.024f), redCanMat);
                CreateVisualPartWithRotation("CanHandlePostB", arsonistGasCanRoot.transform, new Vector3(0f, -0.024f, -0.048f), Quaternion.identity, new Vector3(0.026f, 0.044f, 0.024f), redCanMat);
                CreateVisualPartWithRotation("CanBody", arsonistGasCanRoot.transform, new Vector3(0f, -0.145f, 0f), Quaternion.identity, new Vector3(0.115f, 0.220f, 0.170f), redCanMat);
                CreateVisualPartWithRotation("HazardStripeL", arsonistGasCanRoot.transform, new Vector3(-0.059f, -0.155f, 0f), Quaternion.identity, new Vector3(0.008f, 0.050f, 0.145f), hazardYellowMat);
                CreateVisualPartWithRotation("HazardStripeR", arsonistGasCanRoot.transform, new Vector3(0.059f, -0.155f, 0f), Quaternion.identity, new Vector3(0.008f, 0.050f, 0.145f), hazardYellowMat);
                CreateVisualPartWithRotation("SpoutCap", arsonistGasCanRoot.transform, new Vector3(0f, -0.015f, 0.072f), Quaternion.Euler(34f, 0f, 0f), new Vector3(0.040f, 0.076f, 0.040f), metalMat);
            }

            arsonistGasCanRoot.transform.SetParent(propsRoot != null ? propsRoot : transform, true);

            GameObject spoutTipObj = new GameObject("SpoutTip");
            spoutTipObj.transform.SetParent(arsonistGasCanRoot.transform, false);
            spoutTipObj.transform.localPosition = spoutTipLocalPos;
            arsonistGasSpoutTip = spoutTipObj.transform;

            // 중력 방향(수직 아래)으로 바닥 웅덩이까지 이어지는 휘발유 줄기 (월드 공간 기준)
            GameObject streamObj = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            streamObj.name = "GasPourStream";
            Collider streamCol = streamObj.GetComponent<Collider>();
            if (streamCol != null) Destroy(streamCol);
            streamObj.transform.SetParent(propsRoot != null ? propsRoot : transform, true);
            streamObj.transform.localScale = new Vector3(0.022f, 0.35f, 0.022f);
            Renderer streamRen = streamObj.GetComponent<Renderer>();
            if (streamRen != null && streamMat != null)
            {
                streamRen.sharedMaterial = streamMat;
                streamRen.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            streamObj.SetActive(false);
            arsonistGasStreamObj = streamObj;

            SyncArsonistGasCanToHandPose(0f);
        }

        private void EnsureArsonistGasPuddleSpawned()
        {
            if (arsonistGasPuddleObj != null || arsonistObj == null) return;

            EnsureStaticPropsCreated();
            Vector3 puddlePos = arsonistObj.transform.position + arsonistObj.transform.forward * 0.68f;
            puddlePos.y = 0.014f;

            GameObject puddle = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            puddle.name = "Arsonist_GasPuddle";
            Collider col = puddle.GetComponent<Collider>();
            if (col != null) Destroy(col);
            puddle.transform.SetParent(propsRoot != null ? propsRoot : transform, true);
            puddle.transform.position = puddlePos;
            puddle.transform.rotation = Quaternion.identity;
            puddle.transform.localScale = new Vector3(0.45f, 0.004f, 0.45f);

            Material puddleMat = CreateLitMaterial(new Color(0.14f, 0.11f, 0.06f, 0.92f));
            if (puddleMat != null)
            {
                if (puddleMat.HasProperty("_Smoothness")) puddleMat.SetFloat("_Smoothness", 0.92f);
                if (puddleMat.HasProperty("_Metallic")) puddleMat.SetFloat("_Metallic", 0.35f);
            }

            Renderer ren = puddle.GetComponent<Renderer>();
            if (ren != null && puddleMat != null)
            {
                ren.sharedMaterial = puddleMat;
                ren.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }

            arsonistGasPuddleOrigin = puddlePos;
            arsonistGasPuddleObj = puddle;
        }

        private void UpdateArsonistGasPourVisual(bool pouring, float dt)
        {
            arsonistGasPouringActive = pouring;

            if (pouring && arsonistGasPuddleObj != null)
            {
                Bounds floorBounds = ResolveStoreFloorBounds();
                float maxFloorX = Mathf.Max(2.2f, floorBounds.size.x - 0.50f);
                float maxFloorZ = Mathf.Max(2.2f, floorBounds.size.z - 0.50f);

                // 방화범이 기름을 붓는 동안 일정 영역에서 멈추지 않고 매장 바닥 전역으로 계속 확산
                float spread = 0.50f + arsonistPourElapsed * 0.30f;
                float wobble = 1f + Mathf.Sin(arsonistPourElapsed * 2.4f) * 0.04f;
                float scaleX = Mathf.Min(maxFloorX, spread * wobble);
                float scaleZ = Mathf.Min(maxFloorZ, spread / wobble);
                arsonistGasPuddleObj.transform.localScale = new Vector3(scaleX, 0.004f, scaleZ);

                // 확산 반경이 벽면에 닿으면 외벽 밖으로 뚫지 않고 매장 안쪽으로 자연스럽게 번지도록 중심 보정
                float halfX = scaleX * 0.5f;
                float halfZ = scaleZ * 0.5f;
                float minCx = floorBounds.min.x + 0.25f + halfX;
                float maxCx = floorBounds.max.x - 0.25f - halfX;
                float minCz = floorBounds.min.z + 0.25f + halfZ;
                float maxCz = floorBounds.max.z - 0.25f - halfZ;
                Vector3 pos = arsonistGasPuddleOrigin;
                pos.x = minCx <= maxCx ? Mathf.Clamp(pos.x, minCx, maxCx) : floorBounds.center.x;
                pos.z = minCz <= maxCz ? Mathf.Clamp(pos.z, minCz, maxCz) : floorBounds.center.z;
                pos.y = 0.014f;
                arsonistGasPuddleObj.transform.position = pos;
            }
        }

        private void SyncArsonistGasCanToHandPose(float dt)
        {
            if (arsonistGasCanRoot == null || arsonistObj == null) return;

            Vector3 handGripPos;
            if (arsonistAnim != null && arsonistAnim.TryGetRightHandPalmFrame(out Vector3 palmCenter, out _, out Vector3 back))
            {
                handGripPos = palmCenter - back * 0.015f;
            }
            else if (arsonistAnim != null && arsonistAnim.RightHand != null)
            {
                handGripPos = arsonistAnim.RightHand.position;
            }
            else
            {
                handGripPos = arsonistObj.transform.TransformPoint(new Vector3(0.26f, 0.90f, 0.28f));
            }

            arsonistGasCanRoot.transform.position = handGripPos;

            Quaternion facingRot = Quaternion.LookRotation(arsonistObj.transform.forward, Vector3.up);
            if (arsonistGasPouringActive)
            {
                float pourRock = Mathf.Sin(arsonistPourElapsed * 5.2f) * 8f;
                Quaternion worldPourRot = facingRot * Quaternion.Euler(102f + pourRock, 0f, -10f);
                arsonistGasCanRoot.transform.rotation = dt > 0f
                    ? Quaternion.Slerp(arsonistGasCanRoot.transform.rotation, worldPourRot, dt * 12f)
                    : worldPourRot;
            }
            else
            {
                arsonistGasCanRoot.transform.rotation = dt > 0f
                    ? Quaternion.Slerp(arsonistGasCanRoot.transform.rotation, facingRot, dt * 12f)
                    : facingRot;
            }

            if (arsonistGasStreamObj != null)
            {
                bool showStream = arsonistGasPouringActive && arsonistGasSpoutTip != null;
                arsonistGasStreamObj.SetActive(showStream);
                if (showStream)
                {
                    Vector3 top = arsonistGasSpoutTip.position;
                    Vector3 bottom = new Vector3(top.x, 0.015f, top.z);
                    float height = Mathf.Max(0.08f, top.y - bottom.y);
                    float pulse = 0.84f + Mathf.Sin(Time.unscaledTime * 22f) * 0.18f;
                    arsonistGasStreamObj.transform.position = (top + bottom) * 0.5f;
                    arsonistGasStreamObj.transform.rotation = Quaternion.identity;
                    arsonistGasStreamObj.transform.localScale = new Vector3(0.022f * pulse, height * 0.5f, 0.022f * pulse);
                }
            }
        }

        private void DestroyArsonistGasCanProp()
        {
            if (arsonistGasStreamObj != null)
            {
                Destroy(arsonistGasStreamObj);
                arsonistGasStreamObj = null;
            }
            if (arsonistGasCanRoot != null)
            {
                Destroy(arsonistGasCanRoot);
                arsonistGasCanRoot = null;
            }
            arsonistGasSpoutTip = null;
            arsonistGasPouringActive = false;
        }

        private static bool TryComputeCombinedRendererBounds(GameObject root, out Bounds combined)
        {
            combined = default;
            if (root == null) return false;

            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            bool hasBounds = false;
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null || !r.enabled) continue;
                if (!hasBounds)
                {
                    combined = r.bounds;
                    hasBounds = true;
                }
                else
                {
                    combined.Encapsulate(r.bounds);
                }
            }
            return hasBounds;
        }

        private static bool TrySpawnNormalizedTableProp(
            string resourcePath,
            Transform identityParent,
            Vector3 targetLocalPos,
            Quaternion targetLocalRot,
            float targetMaxExtent)
        {
            GameObject prefab = Resources.Load<GameObject>(resourcePath);
            if (prefab == null || identityParent == null) return false;

            GameObject holder = new GameObject(prefab.name + "_Holder");
            holder.transform.SetParent(identityParent, false);
            holder.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            holder.transform.localScale = Vector3.one;

            GameObject model = Instantiate(prefab, holder.transform, false);
            model.transform.SetLocalPositionAndRotation(Vector3.zero, targetLocalRot);
            model.transform.localScale = Vector3.one;

            // 소형 테이블 소품이 2~3m 거리에서 LOD 컬링되어 사라지지 않도록 LOD0만 활성화하고 LODGroup 제거
            LODGroup[] lodGroups = model.GetComponentsInChildren<LODGroup>(true);
            for (int g = 0; g < lodGroups.Length; g++)
            {
                LODGroup lg = lodGroups[g];
                if (lg == null) continue;
                LOD[] lods = lg.GetLODs();
                for (int l = 1; l < lods.Length; l++)
                {
                    Renderer[] lowRenderers = lods[l].renderers;
                    if (lowRenderers == null) continue;
                    for (int r = 0; r < lowRenderers.Length; r++)
                    {
                        if (lowRenderers[r] != null) lowRenderers[r].enabled = false;
                    }
                }
                if (lods.Length > 0 && lods[0].renderers != null)
                {
                    for (int r = 0; r < lods[0].renderers.Length; r++)
                    {
                        if (lods[0].renderers[r] != null) lods[0].renderers[r].enabled = true;
                    }
                }
                Destroy(lg);
            }

            Collider[] cols = model.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cols.Length; i++)
            {
                if (cols[i] != null) Destroy(cols[i]);
            }

            Rigidbody[] rbs = model.GetComponentsInChildren<Rigidbody>(true);
            for (int i = 0; i < rbs.Length; i++)
            {
                if (rbs[i] != null) Destroy(rbs[i]);
            }

            if (TryComputeCombinedRendererBounds(holder, out Bounds rawBounds))
            {
                float maxExtent = Mathf.Max(rawBounds.size.x, Mathf.Max(rawBounds.size.y, rawBounds.size.z));
                if (maxExtent > 0.0001f)
                {
                    holder.transform.localScale = Vector3.one * (targetMaxExtent / maxExtent);
                }

                if (TryComputeCombinedRendererBounds(holder, out Bounds scaledBounds))
                {
                    holder.transform.localPosition = new Vector3(
                        targetLocalPos.x - scaledBounds.center.x,
                        targetLocalPos.y - scaledBounds.min.y,
                        targetLocalPos.z - scaledBounds.center.z);
                }
            }

            return true;
        }

        private void DestroyArsonistGasPuddle()
        {
            if (arsonistGasPuddleObj != null)
            {
                Destroy(arsonistGasPuddleObj);
                arsonistGasPuddleObj = null;
            }
        }

        private GameObject BuildArsonistFlamesVisual(Transform parent)
        {
            GameObject flames = new GameObject("Arsonist_FlameProps");
            flames.transform.SetParent(parent, false);
            flames.transform.localPosition = new Vector3(0f, 0.10f, 0.42f);

            Material outerMat = CreateLitMaterial(new Color(0.96f, 0.26f, 0.05f, 1f));
            Material innerMat = CreateLitMaterial(new Color(1.00f, 0.78f, 0.14f, 1f));

            CreateVisualPartWithRotation("FlameCenter", flames.transform, new Vector3(0f, 0.14f, 0f), Quaternion.Euler(14f, 25f, 10f), new Vector3(0.24f, 0.34f, 0.24f), outerMat);
            CreateVisualPartWithRotation("FlameCore", flames.transform, new Vector3(0f, 0.19f, 0f), Quaternion.Euler(-12f, 45f, 12f), new Vector3(0.14f, 0.28f, 0.14f), innerMat);
            CreateVisualPartWithRotation("FlameSideL", flames.transform, new Vector3(-0.20f, 0.09f, 0.06f), Quaternion.Euler(10f, -20f, 22f), new Vector3(0.14f, 0.20f, 0.14f), outerMat);
            CreateVisualPartWithRotation("FlameSideR", flames.transform, new Vector3(0.20f, 0.09f, -0.05f), Quaternion.Euler(-8f, 35f, -18f), new Vector3(0.13f, 0.19f, 0.13f), innerMat);
            return flames;
        }

        public bool TryCallPoliceForArsonistByEmployee()
        {
            return DispatchPoliceForArsonist(byEmployee: true);
        }

        public Vector3 GetEmergencyPhoneEmployeePosition()
        {
            EnsureStaticPropsCreated();
            Vector3 desired = emergencyPhoneObj != null
                ? new Vector3(emergencyPhoneObj.transform.position.x, 0f, emergencyPhoneObj.transform.position.z - 0.65f)
                : new Vector3(-3.00f, 0f, -3.02f);
            return SampleNavMeshOrFallback(desired);
        }

        public Vector3 GetCigaretteEmployeePosition()
        {
            EnsureStaticPropsCreated();
            float x = cigaretteCustomerObj != null
                ? Mathf.Clamp(cigaretteCustomerObj.transform.position.x, -6.20f, -4.60f)
                : -5.25f;
            Vector3 desired = new Vector3(x, 0f, -3.10f);
            return SampleNavMeshOrFallback(desired);
        }

        private bool DispatchPoliceForArsonist(bool byEmployee)
        {
            if (!CanReportArsonist)
            {
                if (!byEmployee)
                {
                    if (IsPoliceHandlingArsonist)
                    {
                        NotifyFeedback(CommandFeedbackKind.Info, "POLICE_ALREADY_CALLED", "[긴급 스마트폰] 이미 112 신고가 접수되어 경찰이 출동 중입니다!", playSfx: false);
                    }
                    else
                    {
                        NotifyFeedback(CommandFeedbackKind.Info, "PHONE_IDLE", "[긴급 스마트폰] 현재 신고할 방화범이 없습니다.", playSfx: false);
                    }
                }
                return false;
            }

            hasArsonist = false;
            arsonistRemainingSeconds = 0f;
            if (emergencyPhoneBeaconRenderer != null)
            {
                emergencyPhoneBeaconRenderer.enabled = false;
            }
            UpdateEmergencyPhoneScreenVisual(alertPulseOn: false);

            if (policeOfficerObj != null)
            {
                Destroy(policeOfficerObj);
                policeOfficerObj = null;
                ReleaseArsonistHandcuffs();
                policeOfficerAnim = null;
            }

            Vector3 policeOutside = ResolveDoorOutsideSpawnPosition() + new Vector3(0.45f, 0f, 0.70f);
            policeOfficerObj = SpawnPoliceOfficerNpc(policeOutside, out policeOfficerAnim);

            Vector3 arsonistPos = arsonistObj.transform.position;
            Vector3 doorInside = ResolveDoorInsidePosition();
            Vector3 toDoor = doorInside - arsonistPos;
            toDoor.y = 0f;
            Vector3 approachDir = toDoor.sqrMagnitude > 0.04f ? toDoor.normalized : Vector3.forward;
            Vector3 arrestStandPos = SampleNavMeshOrFallback(arsonistPos + approachDir * 1.15f);

            policePathCorners = ComputeEntrancePath(policeOutside, arrestStandPos);
            policePathCornerIndex = 0;
            policePlayedDoorEnterChime = false;
            policePlayedDoorExitChime = false;

            arsonistPhase = ArsonistPhase.PoliceResponding;
            arsonistPhaseTimer = 0f;
            policeOfficerAnim?.Show(NpcAnimationState.Run);

            if (byEmployee)
            {
                if (employeeDialToneCoroutine != null)
                {
                    StopCoroutine(employeeDialToneCoroutine);
                }
                employeeDialToneCoroutine = StartCoroutine(PlayEmployeeDialAndSirenRoutine());
            }
            else
            {
                PlayEmergencySirenSfx();
            }

            NotifyFeedback(
                CommandFeedbackKind.Accepted,
                "POLICE_CALLED",
                byEmployee
                    ? "[알바 112 신고 완료!] 알바가 휴대폰으로 112에 신고했습니다! 경찰관이 매장으로 출동 중입니다!"
                    : "[112 신고 접수!] 경찰관이 출동했습니다! 매장 안으로 들어와 방화범을 검거합니다!",
                playSfx: false);
            return true;
        }

        private IEnumerator PlayEmployeeDialAndSirenRoutine()
        {
            PlayEmergencyDtmfTone(1);
            yield return new WaitForSeconds(0.15f);
            PlayEmergencyDtmfTone(1);
            yield return new WaitForSeconds(0.15f);
            PlayEmergencyDtmfTone(2);
            yield return new WaitForSeconds(0.22f);
            PlayEmergencySirenSfx();
            employeeDialToneCoroutine = null;
        }

        // =========================================================================
        // 112 Emergency Phone Keypad Modal + Procedural DTMF / Siren SFX
        // =========================================================================

        public bool OpenEmergencyPhoneKeypad()
        {
            if (IsPoliceHandlingArsonist)
            {
                NotifyFeedback(CommandFeedbackKind.Info, "POLICE_ALREADY_CALLED", "[긴급 스마트폰] 이미 112 신고가 접수되어 경찰이 출동 중입니다!", playSfx: false);
                return false;
            }
            if (!CanReportArsonist)
            {
                NotifyFeedback(CommandFeedbackKind.Info, "PHONE_IDLE", "[긴급 스마트폰] 현재 신고할 방화범이 없습니다.", playSfx: false);
                return false;
            }

            EnsureEmergencyPhoneKeypadCreated();
            if (emergencyKeypadModalRootObj == null) return false;

            emergencyKeypadInput = string.Empty;
            emergencyKeypadAutoCloseAt = -1f;
            emergencyKeypadErrorClearAt = -1f;
            isEmergencyKeypadOpen = true;

            emergencyKeypadModalRootObj.SetActive(true);
            UiCrispTypographyUtility.ApplyToHierarchy(emergencyKeypadModalRootObj);
            RefreshEmergencyPhoneKeypadDisplay("키패드 클릭 또는 숫자키로 '112'를 눌러주세요", new Color(0.76f, 0.85f, 0.96f, 1f));

            if (emergencyKeypadModalLock == null && uiController != null)
            {
                emergencyKeypadModalLock = uiController.AcquireExternalModalLock("EmergencyPhoneKeypad");
            }

            uiController?.AudioPlayer?.PlaySfx(StoreSfxId.UiPopupOpenClose, 0.85f);
            return true;
        }

        public void CloseEmergencyPhoneKeypad(bool playCloseSfx = true)
        {
            bool wasOpen = isEmergencyKeypadOpen;
            isEmergencyKeypadOpen = false;
            emergencyKeypadAutoCloseAt = -1f;
            emergencyKeypadErrorClearAt = -1f;
            emergencyKeypadInput = string.Empty;

            if (emergencyKeypadModalRootObj != null && emergencyKeypadModalRootObj.activeSelf)
            {
                emergencyKeypadModalRootObj.SetActive(false);
            }

            if (emergencyKeypadModalLock != null)
            {
                emergencyKeypadModalLock.Dispose();
                emergencyKeypadModalLock = null;
            }

            if (wasOpen && playCloseSfx)
            {
                uiController?.AudioPlayer?.PlaySfx(StoreSfxId.UiPopupOpenClose, 0.72f);
            }
        }

        private void TickEmergencyPhoneKeypad()
        {
            if (!isEmergencyKeypadOpen) return;

            if (emergencyKeypadAutoCloseAt > 0f)
            {
                if (Time.unscaledTime >= emergencyKeypadAutoCloseAt)
                {
                    CloseEmergencyPhoneKeypad(playCloseSfx: false);
                }
                return;
            }

            if (!CanReportArsonist)
            {
                CloseEmergencyPhoneKeypad(playCloseSfx: false);
                return;
            }

            if (emergencyKeypadCountdownText != null)
            {
                emergencyKeypadCountdownText.text = hasArsonist
                    ? $"방화범 위협! 112를 눌러 신고하세요 · 남은 시간 {Mathf.Max(0, Mathf.CeilToInt(arsonistRemainingSeconds))}초"
                    : "방화범 침입 중! 지금 112를 눌러 경찰을 호출하세요";
            }

            if (emergencyKeypadErrorClearAt > 0f && Time.unscaledTime >= emergencyKeypadErrorClearAt)
            {
                emergencyKeypadErrorClearAt = -1f;
                emergencyKeypadInput = string.Empty;
                RefreshEmergencyPhoneKeypadDisplay("긴급 경찰 신고 번호 '112'를 눌러주세요", new Color(0.76f, 0.85f, 0.96f, 1f));
            }

            Keyboard kb = Keyboard.current;
            if (kb == null) return;

            if (kb.escapeKey.wasPressedThisFrame)
            {
                CloseEmergencyPhoneKeypad(playCloseSfx: true);
                return;
            }
            if (kb.backspaceKey.wasPressedThisFrame)
            {
                PressEmergencyKeypadBackspace();
                return;
            }
            if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame)
            {
                SubmitEmergencyPhoneDial();
                return;
            }

            int typedDigit = ReadTypedKeypadDigit(kb);
            if (typedDigit >= 0)
            {
                PressEmergencyKeypadDigit(typedDigit);
            }
        }

        private static int ReadTypedKeypadDigit(Keyboard kb)
        {
            if (kb.digit0Key.wasPressedThisFrame || kb.numpad0Key.wasPressedThisFrame) return 0;
            if (kb.digit1Key.wasPressedThisFrame || kb.numpad1Key.wasPressedThisFrame) return 1;
            if (kb.digit2Key.wasPressedThisFrame || kb.numpad2Key.wasPressedThisFrame) return 2;
            if (kb.digit3Key.wasPressedThisFrame || kb.numpad3Key.wasPressedThisFrame) return 3;
            if (kb.digit4Key.wasPressedThisFrame || kb.numpad4Key.wasPressedThisFrame) return 4;
            if (kb.digit5Key.wasPressedThisFrame || kb.numpad5Key.wasPressedThisFrame) return 5;
            if (kb.digit6Key.wasPressedThisFrame || kb.numpad6Key.wasPressedThisFrame) return 6;
            if (kb.digit7Key.wasPressedThisFrame || kb.numpad7Key.wasPressedThisFrame) return 7;
            if (kb.digit8Key.wasPressedThisFrame || kb.numpad8Key.wasPressedThisFrame) return 8;
            if (kb.digit9Key.wasPressedThisFrame || kb.numpad9Key.wasPressedThisFrame) return 9;
            return -1;
        }

        private void PressEmergencyKeypadDigit(int digit)
        {
            if (!isEmergencyKeypadOpen || emergencyKeypadAutoCloseAt > 0f) return;
            if (digit < 0 || digit > 9) return;

            if (emergencyKeypadErrorClearAt > 0f)
            {
                emergencyKeypadErrorClearAt = -1f;
                emergencyKeypadInput = string.Empty;
            }

            if (emergencyKeypadInput.Length >= 3)
            {
                emergencyKeypadInput = string.Empty;
            }

            emergencyKeypadInput += (char)('0' + digit);
            PlayEmergencyDtmfTone(digit);
            RefreshEmergencyPhoneKeypadDisplay("긴급 신고 번호 '112' 입력 중...", new Color(0.76f, 0.85f, 0.96f, 1f));

            if (emergencyKeypadInput.Length == 3)
            {
                SubmitEmergencyPhoneDial();
            }
        }

        private void PressEmergencyKeypadBackspace()
        {
            if (!isEmergencyKeypadOpen || emergencyKeypadAutoCloseAt > 0f) return;
            emergencyKeypadErrorClearAt = -1f;
            if (emergencyKeypadInput.Length > 0)
            {
                emergencyKeypadInput = emergencyKeypadInput.Substring(0, emergencyKeypadInput.Length - 1);
            }
            uiController?.AudioPlayer?.PlaySfx(StoreSfxId.UiClick, 0.65f);
            RefreshEmergencyPhoneKeypadDisplay("키패드 클릭 또는 숫자키로 '112'를 눌러주세요", new Color(0.76f, 0.85f, 0.96f, 1f));
        }

        private void SubmitEmergencyPhoneDial()
        {
            if (!isEmergencyKeypadOpen || emergencyKeypadAutoCloseAt > 0f) return;

            if (emergencyKeypadInput == "112")
            {
                if (DispatchPoliceForArsonist(byEmployee: false))
                {
                    RefreshEmergencyPhoneKeypadDisplay("112 연결 완료! 경찰관이 출동합니다!", new Color(0.46f, 0.96f, 0.64f, 1f));
                    emergencyKeypadAutoCloseAt = Time.unscaledTime + 0.28f;
                }
                else
                {
                    CloseEmergencyPhoneKeypad(playCloseSfx: false);
                }
                return;
            }

            PlayEmergencyErrorSfx();
            string errMsg = emergencyKeypadInput.Length < 3
                ? "긴급 경찰 신고 번호 3자리 '112'를 눌러주세요!"
                : $"'{emergencyKeypadInput}'은(는) 잘못된 번호입니다! '112'를 눌러주세요!";
            RefreshEmergencyPhoneKeypadDisplay(errMsg, new Color(1.0f, 0.44f, 0.42f, 1f));
            emergencyKeypadErrorClearAt = Time.unscaledTime + 0.65f;
        }

        private void RefreshEmergencyPhoneKeypadDisplay(string hint, Color hintColor)
        {
            if (emergencyKeypadDigitsText != null)
            {
                char d0 = emergencyKeypadInput.Length > 0 ? emergencyKeypadInput[0] : '_';
                char d1 = emergencyKeypadInput.Length > 1 ? emergencyKeypadInput[1] : '_';
                char d2 = emergencyKeypadInput.Length > 2 ? emergencyKeypadInput[2] : '_';
                emergencyKeypadDigitsText.text = $"{d0}   {d1}   {d2}";
            }
            if (emergencyKeypadHintText != null)
            {
                emergencyKeypadHintText.text = hint;
                emergencyKeypadHintText.color = hintColor;
            }
        }

        private void EnsureEmergencyPhoneKeypadCreated()
        {
            if (emergencyKeypadModalRootObj != null) return;

            Font uiFont = ResolveCrispUiFont();

            emergencyKeypadCanvasObj = new GameObject("EmergencyPhoneKeypadCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            Canvas canvas = emergencyKeypadCanvasObj.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 70;

            CanvasScaler scaler = emergencyKeypadCanvasObj.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            emergencyKeypadModalRootObj = new GameObject("EmergencyPhoneKeypadModal", typeof(RectTransform), typeof(Image));
            emergencyKeypadModalRootObj.transform.SetParent(emergencyKeypadCanvasObj.transform, false);
            RectTransform backdropRt = emergencyKeypadModalRootObj.GetComponent<RectTransform>();
            backdropRt.anchorMin = Vector2.zero;
            backdropRt.anchorMax = Vector2.one;
            backdropRt.offsetMin = Vector2.zero;
            backdropRt.offsetMax = Vector2.zero;
            Image backdropImg = emergencyKeypadModalRootObj.GetComponent<Image>();
            backdropImg.color = new Color(0.03f, 0.05f, 0.09f, 0.62f);

            GameObject card = new GameObject("KeypadCard", typeof(RectTransform), typeof(Image));
            card.transform.SetParent(emergencyKeypadModalRootObj.transform, false);
            RectTransform cardRt = card.GetComponent<RectTransform>();
            cardRt.anchorMin = new Vector2(0.5f, 0.5f);
            cardRt.anchorMax = new Vector2(0.5f, 0.5f);
            cardRt.pivot = new Vector2(0.5f, 0.5f);
            cardRt.anchoredPosition = Vector2.zero;
            cardRt.sizeDelta = new Vector2(430f, 610f);
            card.GetComponent<Image>().color = new Color(0.11f, 0.14f, 0.21f, 0.98f);

            // 상단 긴급 레드 포인트 바
            GameObject topBar = new GameObject("TopAccentBar", typeof(RectTransform), typeof(Image));
            topBar.transform.SetParent(card.transform, false);
            RectTransform topBarRt = topBar.GetComponent<RectTransform>();
            topBarRt.anchorMin = new Vector2(0f, 1f);
            topBarRt.anchorMax = new Vector2(1f, 1f);
            topBarRt.pivot = new Vector2(0.5f, 1f);
            topBarRt.anchoredPosition = Vector2.zero;
            topBarRt.sizeDelta = new Vector2(0f, 8f);
            topBar.GetComponent<Image>().color = new Color(0.86f, 0.16f, 0.18f, 1f);

            // 제목
            Text titleTxt = CreateKeypadUiText("Title", card.transform, uiFont, "긴급 신고 스마트폰 (112)", 26, Color.white, TextAnchor.MiddleCenter);
            RectTransform titleRt = titleTxt.rectTransform;
            titleRt.anchorMin = new Vector2(0f, 1f);
            titleRt.anchorMax = new Vector2(1f, 1f);
            titleRt.pivot = new Vector2(0.5f, 1f);
            titleRt.anchoredPosition = new Vector2(0f, -20f);
            titleRt.sizeDelta = new Vector2(-32f, 36f);

            // 실시간 카운트다운 부제목
            emergencyKeypadCountdownText = CreateKeypadUiText(
                "Countdown",
                card.transform,
                uiFont,
                "방화범 위협! 112를 눌러 신고하세요",
                16,
                new Color(1.00f, 0.78f, 0.32f, 1f),
                TextAnchor.MiddleCenter);
            RectTransform cdRt = emergencyKeypadCountdownText.rectTransform;
            cdRt.anchorMin = new Vector2(0f, 1f);
            cdRt.anchorMax = new Vector2(1f, 1f);
            cdRt.pivot = new Vector2(0.5f, 1f);
            cdRt.anchoredPosition = new Vector2(0f, -58f);
            cdRt.sizeDelta = new Vector2(-32f, 26f);

            // LCD 숫자 표시창
            GameObject lcdBox = new GameObject("LcdBox", typeof(RectTransform), typeof(Image));
            lcdBox.transform.SetParent(card.transform, false);
            RectTransform lcdRt = lcdBox.GetComponent<RectTransform>();
            lcdRt.anchorMin = new Vector2(0.5f, 1f);
            lcdRt.anchorMax = new Vector2(0.5f, 1f);
            lcdRt.pivot = new Vector2(0.5f, 1f);
            lcdRt.anchoredPosition = new Vector2(0f, -94f);
            lcdRt.sizeDelta = new Vector2(366f, 94f);
            lcdBox.GetComponent<Image>().color = new Color(0.05f, 0.08f, 0.13f, 1f);

            emergencyKeypadDigitsText = CreateKeypadUiText(
                "Digits",
                lcdBox.transform,
                uiFont,
                "_   _   _",
                38,
                new Color(0.92f, 0.97f, 1.00f, 1f),
                TextAnchor.MiddleCenter);
            RectTransform digRt = emergencyKeypadDigitsText.rectTransform;
            digRt.anchorMin = new Vector2(0f, 0.34f);
            digRt.anchorMax = new Vector2(1f, 0.96f);
            digRt.offsetMin = Vector2.zero;
            digRt.offsetMax = Vector2.zero;

            emergencyKeypadHintText = CreateKeypadUiText(
                "Hint",
                lcdBox.transform,
                uiFont,
                "키패드 클릭 또는 숫자키로 '112'를 눌러주세요",
                14,
                new Color(0.76f, 0.85f, 0.96f, 1f),
                TextAnchor.MiddleCenter);
            RectTransform hintRt = emergencyKeypadHintText.rectTransform;
            hintRt.anchorMin = new Vector2(0f, 0.04f);
            hintRt.anchorMax = new Vector2(1f, 0.36f);
            hintRt.offsetMin = new Vector2(8f, 0f);
            hintRt.offsetMax = new Vector2(-8f, 0f);

            // 3x4 숫자 키패드 그리드 (1~9, 지우기, 0, 신고)
            const float btnW = 110f;
            const float btnH = 72f;
            const float gapX = 18f;
            const float gapY = 14f;
            const float gridStartY = -210f;

            for (int i = 0; i < 9; i++)
            {
                int digit = i + 1;
                int row = i / 3;
                int col = i % 3;
                float x = (col - 1) * (btnW + gapX);
                float y = gridStartY - row * (btnH + gapY);
                CreateKeypadButton(
                    card.transform,
                    uiFont,
                    $"Btn_{digit}",
                    digit.ToString(),
                    28,
                    new Vector2(x, y),
                    new Vector2(btnW, btnH),
                    new Color(0.18f, 0.24f, 0.36f, 1f),
                    () => PressEmergencyKeypadDigit(digit));
            }

            float bottomRowY = gridStartY - 3 * (btnH + gapY);
            CreateKeypadButton(
                card.transform,
                uiFont,
                "Btn_Clear",
                "지우기",
                20,
                new Vector2(-(btnW + gapX), bottomRowY),
                new Vector2(btnW, btnH),
                new Color(0.36f, 0.20f, 0.22f, 1f),
                PressEmergencyKeypadBackspace);

            CreateKeypadButton(
                card.transform,
                uiFont,
                "Btn_0",
                "0",
                28,
                new Vector2(0f, bottomRowY),
                new Vector2(btnW, btnH),
                new Color(0.18f, 0.24f, 0.36f, 1f),
                () => PressEmergencyKeypadDigit(0));

            CreateKeypadButton(
                card.transform,
                uiFont,
                "Btn_Call",
                "신고",
                22,
                new Vector2(btnW + gapX, bottomRowY),
                new Vector2(btnW, btnH),
                new Color(0.14f, 0.56f, 0.30f, 1f),
                SubmitEmergencyPhoneDial);

            // 하단 닫기 버튼
            CreateKeypadButton(
                card.transform,
                uiFont,
                "Btn_Close",
                "닫기 (ESC)",
                18,
                new Vector2(0f, bottomRowY - btnH - 16f),
                new Vector2(210f, 44f),
                new Color(0.24f, 0.27f, 0.34f, 1f),
                () => CloseEmergencyPhoneKeypad(playCloseSfx: true));

            emergencyKeypadModalRootObj.SetActive(false);
        }

        private static Text CreateKeypadUiText(
            string name,
            Transform parent,
            Font font,
            string content,
            int fontSize,
            Color color,
            TextAnchor alignment)
        {
            GameObject obj = new GameObject(name, typeof(RectTransform), typeof(Text));
            obj.transform.SetParent(parent, false);
            Text txt = obj.GetComponent<Text>();
            txt.font = font;
            txt.text = content;
            txt.fontSize = fontSize;
            txt.fontStyle = FontStyle.Normal;
            txt.color = color;
            txt.alignment = alignment;
            txt.raycastTarget = false;
            return txt;
        }

        private static void CreateKeypadButton(
            Transform parent,
            Font font,
            string objName,
            string label,
            int fontSize,
            Vector2 anchoredPos,
            Vector2 size,
            Color baseColor,
            UnityEngine.Events.UnityAction onClick)
        {
            GameObject btnObj = new GameObject(objName, typeof(RectTransform), typeof(Image), typeof(Button));
            btnObj.transform.SetParent(parent, false);
            RectTransform rt = btnObj.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 1f);
            rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;

            Image img = btnObj.GetComponent<Image>();
            img.color = baseColor;

            Button btn = btnObj.GetComponent<Button>();
            ColorBlock colors = btn.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.18f, 1.18f, 1.24f, 1f);
            colors.pressedColor = new Color(0.82f, 0.86f, 0.92f, 1f);
            btn.colors = colors;
            if (onClick != null)
            {
                btn.onClick.AddListener(onClick);
            }

            Text txt = CreateKeypadUiText("Label", btnObj.transform, font, label, fontSize, Color.white, TextAnchor.MiddleCenter);
            RectTransform txtRt = txt.rectTransform;
            txtRt.anchorMin = Vector2.zero;
            txtRt.anchorMax = Vector2.one;
            txtRt.offsetMin = Vector2.zero;
            txtRt.offsetMax = Vector2.zero;
        }

        private static Font ResolveCrispUiFont()
        {
            Text[] allTexts = FindObjectsByType<Text>(FindObjectsInactive.Include);
            Font fallbackFont = null;
            for (int i = 0; i < allTexts.Length; i++)
            {
                Font f = allTexts[i] != null ? allTexts[i].font : null;
                if (f == null) continue;
                string fn = f.name ?? string.Empty;
                bool isHandwriting =
                    fn.IndexOf("Kyobo", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    fn.IndexOf("Hand", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    fn.IndexOf("Paper", StringComparison.OrdinalIgnoreCase) >= 0;
                if (!isHandwriting)
                {
                    if (fn.IndexOf("Busan", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        fn.IndexOf("Noto", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        fn.IndexOf("Pretendard", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        fn.IndexOf("Nanum", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        fn.IndexOf("Malgun", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return f;
                    }
                    if (fallbackFont == null) fallbackFont = f;
                }
            }

            if (fallbackFont != null) return fallbackFont;

            Font loaded = Resources.Load<Font>("Fonts/NotoSansKR-Regular");
            if (loaded != null) return loaded;

            return Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }

        private void EnsureEmergencyAudioReady()
        {
            if (emergencyAudioSource == null)
            {
                EnsureStaticPropsCreated();
                GameObject srcObj = new GameObject("EmergencyPhone_AudioSource");
                srcObj.transform.SetParent(propsRoot != null ? propsRoot : transform, false);
                emergencyAudioSource = srcObj.AddComponent<AudioSource>();
                emergencyAudioSource.playOnAwake = false;
                emergencyAudioSource.loop = false;
                emergencyAudioSource.spatialBlend = 0f;
            }

            if (emergencyDtmfClips == null)
            {
                // 실제 전화기 DTMF 듀얼 톤 주파수 (0~9)
                float[] lowFreqs = { 941f, 697f, 697f, 697f, 770f, 770f, 770f, 852f, 852f, 852f };
                float[] highFreqs = { 1336f, 1209f, 1336f, 1477f, 1209f, 1336f, 1477f, 1209f, 1336f, 1477f };
                emergencyDtmfClips = new AudioClip[10];
                for (int d = 0; d < 10; d++)
                {
                    emergencyDtmfClips[d] = CreateDualToneClip($"DTMF_{d}", lowFreqs[d], highFreqs[d], 0.095f, 0.34f);
                }
            }

            if (emergencyErrorClip == null)
            {
                emergencyErrorClip = CreateErrorBuzzClip();
            }

            if (!hasLoadedCustomDailySfx)
            {
                hasLoadedCustomDailySfx = true;
                shelfCrashClip = Resources.Load<AudioClip>("Audio/SFX_ShelfCrash");
                drainWaterClip = Resources.Load<AudioClip>("Audio/SFX_DrainWaterSink");
                gasolinePourClip = Resources.Load<AudioClip>("Audio/SFX_GasolinePour");
                lighterIgniteClip = Resources.Load<AudioClip>("Audio/SFX_LighterIgnite");
                shoplifterFootstepClip = Resources.Load<AudioClip>("Audio/SFX_ThiefRunningFootsteps");
            }

            if (emergencySirenClip == null)
            {
                AudioClip loadedSiren = Resources.Load<AudioClip>("Audio/SFX_PoliceSirenDistant");
                if (loadedSiren != null)
                {
                    emergencySirenClip = loadedSiren;
                    emergencySirenClipIsProcedural = false;
                }
                else
                {
                    emergencySirenClip = CreatePoliceSirenClip();
                    emergencySirenClipIsProcedural = true;
                }
            }

            if (emergencySirenAudioSource == null)
            {
                EnsureStaticPropsCreated();
                GameObject sirenObj = new GameObject("EmergencySiren_AudioSource");
                sirenObj.transform.SetParent(propsRoot != null ? propsRoot : transform, false);
                emergencySirenAudioSource = sirenObj.AddComponent<AudioSource>();
                emergencySirenAudioSource.playOnAwake = false;
                emergencySirenAudioSource.loop = true;
                emergencySirenAudioSource.spatialBlend = 0f;
                emergencySirenAudioSource.volume = 0f;
            }

            if (drainWaterAudioSource == null)
            {
                EnsureStaticPropsCreated();
                GameObject drainObj = new GameObject("FloorDrainWater_AudioSource");
                drainObj.transform.SetParent(propsRoot != null ? propsRoot : transform, false);
                drainWaterAudioSource = drainObj.AddComponent<AudioSource>();
                drainWaterAudioSource.playOnAwake = false;
                drainWaterAudioSource.loop = true;
                drainWaterAudioSource.spatialBlend = 0f;
                drainWaterAudioSource.volume = 0f;
            }

            if (drainWaterBoostAudioSource == null)
            {
                EnsureStaticPropsCreated();
                GameObject drainBoostObj = new GameObject("FloorDrainWaterBoost_AudioSource");
                drainBoostObj.transform.SetParent(propsRoot != null ? propsRoot : transform, false);
                drainWaterBoostAudioSource = drainBoostObj.AddComponent<AudioSource>();
                drainWaterBoostAudioSource.playOnAwake = false;
                drainWaterBoostAudioSource.loop = true;
                drainWaterBoostAudioSource.spatialBlend = 0f;
                drainWaterBoostAudioSource.volume = 0f;
            }

            if (arsonistPourAudioSource == null)
            {
                EnsureStaticPropsCreated();
                GameObject pourObj = new GameObject("ArsonistGasPour_AudioSource");
                pourObj.transform.SetParent(propsRoot != null ? propsRoot : transform, false);
                arsonistPourAudioSource = pourObj.AddComponent<AudioSource>();
                arsonistPourAudioSource.playOnAwake = false;
                arsonistPourAudioSource.loop = true;
                arsonistPourAudioSource.spatialBlend = 0f;
                arsonistPourAudioSource.volume = 0f;
            }

            if (arsonistLighterAudioSource == null)
            {
                EnsureStaticPropsCreated();
                GameObject lighterObj = new GameObject("ArsonistLighter_AudioSource");
                lighterObj.transform.SetParent(propsRoot != null ? propsRoot : transform, false);
                arsonistLighterAudioSource = lighterObj.AddComponent<AudioSource>();
                arsonistLighterAudioSource.playOnAwake = false;
                arsonistLighterAudioSource.loop = false;
                arsonistLighterAudioSource.spatialBlend = 0f;
                arsonistLighterAudioSource.volume = 0f;
            }
        }

        private void PlayShelfCrashSfx(float volumeScale = 0.88f)
        {
            EnsureEmergencyAudioReady();
            if (emergencyAudioSource != null && shelfCrashClip != null)
            {
                emergencyAudioSource.PlayOneShot(shelfCrashClip, Mathf.Clamp01(volumeScale) * GetEffectiveSfxVolume());
            }
            else
            {
                uiController?.AudioPlayer?.PlaySfx(StoreSfxId.ItemPickupOrPlace, 0.9f);
            }
        }

        private void PlayLighterIgniteSfx(float volumeScale = 0.76f)
        {
            EnsureEmergencyAudioReady();
            if (arsonistLighterAudioSource != null && lighterIgniteClip != null)
            {
                arsonistLighterAudioSource.Stop();
                arsonistLighterAudioSource.clip = lighterIgniteClip;
                arsonistLighterAudioSource.time = 0f;
                arsonistLighterAudioSource.volume = Mathf.Clamp01(volumeScale) * GetEffectiveSfxVolume();
                arsonistLighterAudioSource.Play();
            }
        }

        private void StopArsonistLighterAudioImmediate()
        {
            if (arsonistLighterAudioSource != null)
            {
                arsonistLighterAudioSource.volume = 0f;
                if (arsonistLighterAudioSource.isPlaying)
                {
                    arsonistLighterAudioSource.Stop();
                }
            }
        }

        private void UpdateDrainWaterLoopAudio(bool shouldPlay, float dt)
        {
            if (shouldPlay)
            {
                EnsureEmergencyAudioReady();
            }

            if (drainWaterAudioSource == null || drainWaterClip == null) return;

            float effSfx = GetEffectiveSfxVolume();
            float primaryTarget = shouldPlay ? 0.92f * effSfx : 0f;

            if (shouldPlay)
            {
                if (drainWaterAudioSource.clip != drainWaterClip)
                {
                    drainWaterAudioSource.clip = drainWaterClip;
                }
                if (!drainWaterAudioSource.isPlaying)
                {
                    drainWaterAudioSource.time = 0f;
                    drainWaterAudioSource.volume = 0f;
                    drainWaterAudioSource.Play();
                }
                drainWaterAudioSource.volume = Mathf.MoveTowards(drainWaterAudioSource.volume, primaryTarget, dt * 8.0f);
            }
            else
            {
                if (drainWaterAudioSource.isPlaying)
                {
                    drainWaterAudioSource.volume = Mathf.MoveTowards(drainWaterAudioSource.volume, 0f, dt * 10.0f);
                    if (drainWaterAudioSource.volume <= 0.005f)
                    {
                        drainWaterAudioSource.volume = 0f;
                        drainWaterAudioSource.Stop();
                    }
                }
            }

            if (drainWaterBoostAudioSource != null && drainWaterBoostAudioSource.isPlaying)
            {
                drainWaterBoostAudioSource.volume = 0f;
                drainWaterBoostAudioSource.Stop();
            }
        }

        private void StopDrainWaterLoopImmediate()
        {
            if (drainWaterAudioSource != null)
            {
                drainWaterAudioSource.volume = 0f;
                if (drainWaterAudioSource.isPlaying)
                {
                    drainWaterAudioSource.Stop();
                }
            }
            if (drainWaterBoostAudioSource != null)
            {
                drainWaterBoostAudioSource.volume = 0f;
                if (drainWaterBoostAudioSource.isPlaying)
                {
                    drainWaterBoostAudioSource.Stop();
                }
            }
        }

        private const float ArsonistPourMaxGain = 0.34f;
        private const float ArsonistPourPhaseSeconds = 2.85f;
        private const float ArsonistPourFadeInSeconds = 0.45f;
        private const float ArsonistPourFadeOutSeconds = 0.50f;
        private const float ArsonistLighterPhaseSeconds = 2.55f;

        private void BeginArsonistPourAndLighterCycle()
        {
            EnsureEmergencyAudioReady();
            StopArsonistLighterAudioImmediate();
            StartArsonistPourSound();
            arsonistNextStepIsLighter = true;
            arsonistActionAudioDuration = ArsonistPourPhaseSeconds;
            arsonistActionAudioTimer = ArsonistPourPhaseSeconds;
        }

        private void TickArsonistPourAndLighterAudio(float dt)
        {
            if (arsonistActionAudioTimer <= 0f)
            {
                BeginArsonistPourAndLighterCycle();
                return;
            }

            arsonistActionAudioTimer -= dt;

            if (arsonistNextStepIsLighter)
            {
                // 기름 붓는 소리: 자연스러운 페이드 인 / 페이드 아웃 엔벨로프 적용
                if (arsonistPourAudioSource != null && arsonistPourAudioSource.isPlaying)
                {
                    float elapsed = Mathf.Max(0f, arsonistActionAudioDuration - arsonistActionAudioTimer);
                    float remaining = Mathf.Max(0f, arsonistActionAudioTimer);
                    float fadeIn01 = Mathf.Clamp01(elapsed / ArsonistPourFadeInSeconds);
                    float fadeOut01 = Mathf.Clamp01(remaining / ArsonistPourFadeOutSeconds);
                    float envelope = Mathf.SmoothStep(0f, 1f, Mathf.Min(fadeIn01, fadeOut01));
                    arsonistPourAudioSource.volume = ArsonistPourMaxGain * envelope * GetEffectiveSfxVolume();
                }

                if (arsonistActionAudioTimer > 0f) return;

                // 기름 붓기 페이드 아웃 완료 → 라이터 시동 소리 재생
                StopArsonistPourAudioImmediate();
                PlayLighterIgniteSfx(0.76f);
                arsonistNextStepIsLighter = false;
                arsonistActionAudioDuration = ArsonistLighterPhaseSeconds;
                arsonistActionAudioTimer = ArsonistLighterPhaseSeconds;
            }
            else
            {
                if (arsonistLighterAudioSource != null && arsonistLighterAudioSource.isPlaying)
                {
                    arsonistLighterAudioSource.volume = 0.76f * GetEffectiveSfxVolume();
                }

                if (arsonistActionAudioTimer > 0f) return;

                // 라이터 시동 직후 다시 기름 붓는 소리 페이드 인 시작
                StopArsonistLighterAudioImmediate();
                StartArsonistPourSound();
                arsonistNextStepIsLighter = true;
                arsonistActionAudioDuration = ArsonistPourPhaseSeconds;
                arsonistActionAudioTimer = ArsonistPourPhaseSeconds;
            }
        }

        private void StartArsonistPourSound()
        {
            EnsureEmergencyAudioReady();
            AudioClip pourClip = gasolinePourClip != null ? gasolinePourClip : drainWaterClip;
            if (arsonistPourAudioSource == null || pourClip == null) return;

            if (arsonistPourAudioSource.clip != pourClip)
            {
                arsonistPourAudioSource.clip = pourClip;
            }
            arsonistPourAudioSource.pitch = 1.0f;
            arsonistPourAudioSource.volume = 0f;
            arsonistPourAudioSource.time = 0f;
            arsonistPourAudioSource.Play();
        }

        private void StopArsonistPourAudioImmediate()
        {
            if (arsonistPourAudioSource != null)
            {
                arsonistPourAudioSource.volume = 0f;
                if (arsonistPourAudioSource.isPlaying)
                {
                    arsonistPourAudioSource.Stop();
                }
            }
        }

        private void StartEmergencySirenLoop(float targetGain, bool restart)
        {
            EnsureEmergencyAudioReady();
            emergencySirenTargetGain = Mathf.Clamp01(targetGain);
            if (emergencySirenAudioSource == null || emergencySirenClip == null) return;

            if (emergencySirenAudioSource.clip != emergencySirenClip)
            {
                emergencySirenAudioSource.clip = emergencySirenClip;
            }
            emergencySirenAudioSource.loop = !emergencySirenClipIsProcedural;

            if (restart || !emergencySirenAudioSource.isPlaying)
            {
                emergencySirenAudioSource.Stop();
                emergencySirenAudioSource.time = 0f;
                emergencySirenAudioSource.volume = Mathf.Min(emergencySirenAudioSource.volume, emergencySirenTargetGain * GetEffectiveSfxVolume());
                emergencySirenAudioSource.Play();
            }
        }

        private void UpdateEmergencySirenLoop(float dt)
        {
            if (emergencySirenAudioSource == null || !emergencySirenAudioSource.isPlaying) return;
            float targetVol = emergencySirenTargetGain * GetEffectiveSfxVolume();
            emergencySirenAudioSource.volume = Mathf.MoveTowards(emergencySirenAudioSource.volume, targetVol, dt * 1.8f);
        }

        private void StopEmergencySirenLoopImmediate()
        {
            emergencySirenTargetGain = 0f;
            if (emergencySirenAudioSource != null)
            {
                emergencySirenAudioSource.volume = 0f;
                if (emergencySirenAudioSource.isPlaying)
                {
                    emergencySirenAudioSource.Stop();
                }
            }
        }

        private void EnsureShoplifterFootstepAudioReady()
        {
            EnsureEmergencyAudioReady();
            if (shoplifterFootstepClip == null || shoplifterObj == null) return;

            if (shoplifterFootstepAudioSource == null)
            {
                GameObject srcObj = new GameObject("ShoplifterFootsteps_AudioSource");
                srcObj.transform.SetParent(shoplifterObj.transform, false);
                shoplifterFootstepAudioSource = srcObj.AddComponent<AudioSource>();
                shoplifterFootstepAudioSource.playOnAwake = false;
                shoplifterFootstepAudioSource.loop = true;
                // 도둑이 훔치고 도주할 때 매장 어디서든 즉시 들리면서 방향감도 살짝 느껴지도록 설정
                shoplifterFootstepAudioSource.spatialBlend = 0.25f;
                shoplifterFootstepAudioSource.rolloffMode = AudioRolloffMode.Linear;
                shoplifterFootstepAudioSource.minDistance = 5.5f;
                shoplifterFootstepAudioSource.maxDistance = 26f;
                shoplifterFootstepAudioSource.volume = 0f;
                shoplifterFootstepAudioSource.clip = shoplifterFootstepClip;
            }
        }

        private void UpdateShoplifterFootstepAudio(bool isMoving, bool isFleeing, float dt)
        {
            if (isMoving)
            {
                EnsureShoplifterFootstepAudioReady();
            }

            if (shoplifterFootstepAudioSource == null || shoplifterFootstepClip == null) return;

            float targetGain = isMoving ? (isFleeing ? 0.96f : 0.78f) : 0f;
            float targetVol = targetGain * GetEffectiveSfxVolume();

            if (isMoving)
            {
                if (shoplifterFootstepAudioSource.clip != shoplifterFootstepClip)
                {
                    shoplifterFootstepAudioSource.clip = shoplifterFootstepClip;
                }
                shoplifterFootstepAudioSource.pitch = isFleeing ? 1.15f : 0.96f;
                if (!shoplifterFootstepAudioSource.isPlaying)
                {
                    shoplifterFootstepAudioSource.time = 0f;
                    shoplifterFootstepAudioSource.volume = dt <= 0.0001f ? targetVol : Mathf.Max(shoplifterFootstepAudioSource.volume, targetVol * 0.5f);
                    shoplifterFootstepAudioSource.Play();
                }
                shoplifterFootstepAudioSource.volume = dt <= 0.0001f
                    ? targetVol
                    : Mathf.MoveTowards(shoplifterFootstepAudioSource.volume, targetVol, dt * 8.0f);
            }
            else if (shoplifterFootstepAudioSource.isPlaying)
            {
                shoplifterFootstepAudioSource.volume = dt <= 0.0001f
                    ? 0f
                    : Mathf.MoveTowards(shoplifterFootstepAudioSource.volume, 0f, dt * 11.0f);
                if (shoplifterFootstepAudioSource.volume <= 0.005f)
                {
                    shoplifterFootstepAudioSource.volume = 0f;
                    shoplifterFootstepAudioSource.Pause();
                }
            }
        }

        private void StopShoplifterFootstepsImmediate()
        {
            if (shoplifterFootstepAudioSource != null)
            {
                shoplifterFootstepAudioSource.volume = 0f;
                if (shoplifterFootstepAudioSource.isPlaying)
                {
                    shoplifterFootstepAudioSource.Stop();
                }
            }
        }

        private float GetEffectiveSfxVolume()
        {
            if (uiController != null && uiController.AudioPlayer != null)
            {
                return Mathf.Clamp01(uiController.AudioPlayer.VolumeState.EffectiveSfxVolume);
            }
            return 0.85f;
        }

        private void PlayEmergencyDtmfTone(int digit)
        {
            if (digit < 0 || digit > 9) return;
            EnsureEmergencyAudioReady();
            if (emergencyAudioSource != null && emergencyDtmfClips != null && emergencyDtmfClips[digit] != null)
            {
                emergencyAudioSource.PlayOneShot(emergencyDtmfClips[digit], 0.72f * GetEffectiveSfxVolume());
            }
        }

        private void PlayEmergencyErrorSfx()
        {
            EnsureEmergencyAudioReady();
            if (emergencyAudioSource != null && emergencyErrorClip != null)
            {
                emergencyAudioSource.PlayOneShot(emergencyErrorClip, 0.72f * GetEffectiveSfxVolume());
            }
        }

        private void PlayEmergencySirenSfx()
        {
            EnsureEmergencyAudioReady();
            if (emergencySirenClip != null && !emergencySirenClipIsProcedural)
            {
                StartEmergencySirenLoop(targetGain: 0.66f, restart: false);
            }
            else if (emergencyAudioSource != null && emergencySirenClip != null)
            {
                emergencyAudioSource.PlayOneShot(emergencySirenClip, 0.56f * GetEffectiveSfxVolume());
            }
        }

        private static AudioClip CreateDualToneClip(string clipName, float freqA, float freqB, float durationSec, float amp)
        {
            const int sr = 22050;
            int samples = Mathf.Max(1, Mathf.RoundToInt(sr * durationSec));
            float[] data = new float[samples];
            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)sr;
                float env = Mathf.Min(1f, i / (sr * 0.008f)) * Mathf.Min(1f, (samples - 1 - i) / (sr * 0.012f));
                data[i] = (Mathf.Sin(2f * Mathf.PI * freqA * t) + Mathf.Sin(2f * Mathf.PI * freqB * t)) * 0.5f * amp * env;
            }
            AudioClip clip = AudioClip.Create(clipName, samples, 1, sr, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateErrorBuzzClip()
        {
            const int sr = 22050;
            const float duration = 0.24f;
            int samples = Mathf.RoundToInt(sr * duration);
            float[] data = new float[samples];
            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)sr;
                bool active = (t < 0.095f) || (t >= 0.135f && t < 0.23f);
                if (!active) continue;
                float s = Mathf.Sin(2f * Mathf.PI * 240f * t) * 0.6f + Mathf.Sin(2f * Mathf.PI * 310f * t) * 0.4f;
                data[i] = s * 0.30f;
            }
            AudioClip clip = AudioClip.Create("EmergencyKeypadError", samples, 1, sr, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreatePoliceSirenClip()
        {
            const int sr = 22050;
            const float duration = 2.15f;
            int samples = Mathf.RoundToInt(sr * duration);
            float[] data = new float[samples];
            float phase = 0f;
            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)sr;
                // 한국 경찰 순찰차 스타일 하이-로우 사이렌 (660Hz <-> 920Hz 부드러운 웨이브)
                float mod = 0.5f + 0.5f * Mathf.Sin(2f * Mathf.PI * 1.45f * t - Mathf.PI * 0.5f);
                float freq = Mathf.Lerp(650f, 940f, mod);
                phase += 2f * Mathf.PI * freq / sr;
                float fadeIn = Mathf.Clamp01(t / 0.18f);
                float fadeOut = Mathf.Clamp01((duration - t) / 0.40f);
                float tone = Mathf.Sin(phase) * 0.72f + Mathf.Sin(phase * 2f) * 0.18f;
                data[i] = tone * 0.34f * fadeIn * fadeOut;
            }
            AudioClip clip = AudioClip.Create("PolicePatrolSiren", samples, 1, sr, false);
            clip.SetData(data, 0);
            return clip;
        }

        private void ReleaseEmergencyProceduralClips()
        {
            if (emergencyDtmfClips != null)
            {
                for (int i = 0; i < emergencyDtmfClips.Length; i++)
                {
                    if (emergencyDtmfClips[i] != null) Destroy(emergencyDtmfClips[i]);
                }
                emergencyDtmfClips = null;
            }
            if (emergencyErrorClip != null)
            {
                Destroy(emergencyErrorClip);
                emergencyErrorClip = null;
            }
            if (emergencySirenClip != null)
            {
                if (emergencySirenClipIsProcedural)
                {
                    Destroy(emergencySirenClip);
                }
                emergencySirenClip = null;
                emergencySirenClipIsProcedural = false;
            }
            shelfCrashClip = null;
            drainWaterClip = null;
            gasolinePourClip = null;
            lighterIgniteClip = null;
            shoplifterFootstepClip = null;
            hasLoadedCustomDailySfx = false;
        }

        private void ReleaseArsonistHandcuffs()
        {
            if (arsonistHandcuffs != null)
            {
                arsonistHandcuffs.Release();
                arsonistHandcuffs = null;
            }
            policeHandcuffsSnapped = false;
        }

        private void ClearArsonist()
        {
            CloseEmergencyPhoneKeypad(playCloseSfx: false);
            StopEmergencySirenLoopImmediate();
            StopArsonistPourAudioImmediate();
            StopArsonistLighterAudioImmediate();
            if (emergencyAudioSource != null && emergencyAudioSource.isPlaying)
            {
                emergencyAudioSource.Stop();
            }
            arsonistNextStepIsLighter = false;
            arsonistActionAudioTimer = 0f;
            arsonistActionAudioDuration = 0f;
            if (employeeDialToneCoroutine != null)
            {
                StopCoroutine(employeeDialToneCoroutine);
                employeeDialToneCoroutine = null;
            }
            hasArsonist = false;
            arsonistPhase = ArsonistPhase.None;
            arsonistPhaseTimer = 0f;
            arsonistRemainingSeconds = 0f;
            arsonistPathCorners = null;
            arsonistPathCornerIndex = 0;
            arsonistAnim = null;
            arsonistPourElapsed = 0f;
            DestroyArsonistGasCanProp();
            DestroyArsonistGasPuddle();
            if (arsonistFlameRoot != null)
            {
                Destroy(arsonistFlameRoot);
                arsonistFlameRoot = null;
            }
            if (arsonistObj != null)
            {
                Destroy(arsonistObj);
                arsonistObj = null;
            }
            if (policeOfficerObj != null)
            {
                Destroy(policeOfficerObj);
                policeOfficerObj = null;
            }
            ReleaseArsonistHandcuffs();
            policeOfficerAnim = null;
            policePathCorners = null;
            policePathCornerIndex = 0;
            policePlayedDoorEnterChime = false;
            policePlayedDoorExitChime = false;
            if (emergencyPhoneBeaconRenderer != null)
            {
                emergencyPhoneBeaconRenderer.enabled = false;
            }
            UpdateEmergencyPhoneScreenVisual(alertPulseOn: false);
        }

        // =========================================================================
        // Day 7: HQ Auditor Patrol (Entrance -> Inspect & Patrol -> Exit)
        // =========================================================================

        private void TickHqAuditor(float dt)
        {
            if (auditorObj == null || auditorPhase == AuditorPhase.None) return;

            auditorPhaseTimer += dt;
            Transform badgeTr = auditorObj.transform.Find("OverheadMarker");
            if (badgeTr != null)
            {
                badgeTr.Rotate(0f, 65f * dt, 0f);
            }

            switch (auditorPhase)
            {
                case AuditorPhase.Entering:
                {
                    ShowPreferredAnimation(auditorAnim, NpcAnimationState.WalkTexting, NpcAnimationState.Walk);
                    bool arrived = AdvanceAlongCorners(auditorObj.transform, auditorPathCorners, ref auditorPathCornerIndex, 1.85f, dt);
                    if (arrived || auditorPhaseTimer >= 16f)
                    {
                        BeginAuditorInspection();
                    }
                    break;
                }

                case AuditorPhase.Inspecting:
                {
                    if (auditorAnim != null)
                    {
                        if (auditorPhaseTimer < 1.75f)
                        {
                            NpcAnimationState fallbackState = auditorAnim.CanShow(NpcAnimationState.Consider)
                                ? NpcAnimationState.Consider
                                : NpcAnimationState.Wait;
                            ShowPreferredAnimation(auditorAnim, NpcAnimationState.IdleTexting, fallbackState);
                        }
                        else
                        {
                            // 매장이 깨끗하면 엄지척, 미처리 오염/이벤트가 있으면 경고 제스처
                            bool storeHasIssues = ActiveTotalEventCount > 0;
                            ShowPreferredAnimation(
                                auditorAnim,
                                storeHasIssues ? NpcAnimationState.Warn : NpcAnimationState.ThumbsUp,
                                NpcAnimationState.Wait);
                        }
                    }

                    if (auditorPhaseTimer >= 2.65f)
                    {
                        auditorWaypointIndex = (auditorWaypointIndex + 1) % auditorPatrolPoints.Length;
                        auditorPathCorners = ComputeNavPathCorners(auditorObj.transform.position, auditorPatrolPoints[auditorWaypointIndex]);
                        auditorPathCornerIndex = 0;
                        auditorPhase = AuditorPhase.Patrolling;
                        auditorPhaseTimer = 0f;
                        ShowPreferredAnimation(auditorAnim, NpcAnimationState.WalkTexting, NpcAnimationState.Walk);
                    }
                    break;
                }

                case AuditorPhase.Patrolling:
                {
                    ShowPreferredAnimation(auditorAnim, NpcAnimationState.WalkTexting, NpcAnimationState.Walk);
                    bool arrived = AdvanceAlongCorners(auditorObj.transform, auditorPathCorners, ref auditorPathCornerIndex, 1.45f, dt);
                    if (arrived || auditorPhaseTimer >= 14f)
                    {
                        BeginAuditorInspection();
                    }
                    break;
                }

                case AuditorPhase.Leaving:
                {
                    ShowPreferredAnimation(auditorAnim, NpcAnimationState.WalkTexting, NpcAnimationState.Walk);
                    bool exited = AdvanceAlongCorners(auditorObj.transform, auditorPathCorners, ref auditorPathCornerIndex, 2.0f, dt);
                    if (exited || auditorPhaseTimer >= 16f)
                    {
                        DestroyAuditorImmediately();
                    }
                    break;
                }
            }
        }

        private void BeginAuditorInspection()
        {
            auditorPhase = AuditorPhase.Inspecting;
            auditorPhaseTimer = 0f;
            if (auditorAnim != null)
            {
                NpcAnimationState fallbackState = auditorAnim.CanShow(NpcAnimationState.Consider)
                    ? NpcAnimationState.Consider
                    : NpcAnimationState.Wait;
                ShowPreferredAnimation(auditorAnim, NpcAnimationState.IdleTexting, fallbackState);
            }
        }

        private static void ShowPreferredAnimation(
            NpcCharacterAnimation anim,
            NpcAnimationState primary,
            NpcAnimationState fallback,
            Vector3? target = null,
            float progress = 0f)
        {
            if (anim == null) return;
            NpcAnimationState state = anim.CanShow(primary) ? primary : fallback;
            anim.Show(state, target, progress);
        }

        // =========================================================================
        // Unified Player [E] Prompt & Interaction
        // =========================================================================

        public bool TryGetLookedAtEventPrompt(Camera cam, out string prompt, out DailyEventInteractKind kind, out int subId)
        {
            prompt = string.Empty;
            kind = DailyEventInteractKind.None;
            subId = -1;
            if (cam == null) return false;

            float maxDist = Mathf.Clamp(playerInteractDistance, 1.5f, 4.5f);
            Ray ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            RaycastHit[] hits = Physics.RaycastAll(ray, maxDist, ~0, QueryTriggerInteraction.Collide);
            Transform playerRoot = cam.transform.root;
            float bestDist = float.MaxValue;
            DailyEventInteractableMarker matched = null;

            for (int i = 0; i < hits.Length; i++)
            {
                Transform tr = hits[i].transform;
                if (tr == null) continue;
                if (playerRoot != null && (tr == playerRoot || tr.IsChildOf(playerRoot))) continue;

                DailyEventInteractableMarker marker = tr.GetComponentInParent<DailyEventInteractableMarker>();
                if (marker != null && marker.enabled && marker.gameObject.activeInHierarchy && hits[i].distance < bestDist)
                {
                    bestDist = hits[i].distance;
                    matched = marker;
                }
            }

            if (matched == null) return false;

            kind = matched.Kind;
            subId = matched.SubId;
            return TryBuildInteractPrompt(kind, subId, out prompt);
        }

        private bool TryBuildInteractPrompt(DailyEventInteractKind kind, int subId, out string prompt)
        {
            prompt = string.Empty;
            switch (kind)
            {
                case DailyEventInteractKind.CigarettePack:
                    if (subId < 0 || subId >= CigaretteBrandNames.Length) return false;
                    string brand = CigaretteBrandNames[subId];
                    if (hasCigaretteOrder)
                    {
                        string wanted = CigaretteBrandNames[requestedCigaretteIndex];
                        prompt = subId == requestedCigaretteIndex
                            ? $"[E]  {brand} 꺼내기 (손님 요청 담배!)"
                            : $"[E]  {brand} (요청 담배: {wanted})";
                    }
                    else
                    {
                        prompt = $"[담배 진열대]  {brand} (현재 담배 요청 없음)";
                    }
                    return true;

                case DailyEventInteractKind.CigaretteCustomer:
                    if (!hasCigaretteOrder) return false;
                    string reqBrand = CigaretteBrandNames[requestedCigaretteIndex];
                    prompt = playerHeldCigaretteIndex == requestedCigaretteIndex
                        ? $"[E]  '{reqBrand}' 계산 및 건네주기 (+{cigaretteRewardWon:N0}원)"
                        : $"[담배 손님]  '{reqBrand}' 요청 중 ({Mathf.CeilToInt(cigaretteRemainingSeconds)}초) · 뒤쪽 담배 진열대에서 [E]로 꺼내오세요";
                    return true;

                case DailyEventInteractKind.DiningTrash:
                    prompt = "[E]  취식 테이블 쓰레기 정리하기";
                    return true;

                case DailyEventInteractKind.MessyShelf:
                {
                    ActiveMessyShelf targetMess = null;
                    for (int i = 0; i < activeMessyShelves.Count; i++)
                    {
                        if (activeMessyShelves[i].Id == subId)
                        {
                            targetMess = activeMessyShelves[i];
                            break;
                        }
                    }
                    if (targetMess == null) return false;

                    int totalItems = targetMess.ThrownItems != null ? targetMess.ThrownItems.Count : 0;
                    int returnedItems = 0;
                    if (targetMess.ThrownItems != null)
                    {
                        for (int i = 0; i < targetMess.ThrownItems.Count; i++)
                        {
                            if (targetMess.ThrownItems[i] != null && targetMess.ThrownItems[i].Returned)
                            {
                                returnedItems++;
                            }
                        }
                    }

                    int pct = Mathf.Clamp(Mathf.RoundToInt(targetMess.CleanProgress01 * 100f), 0, 100);
                    if (playerHoldingMessyShelfId == subId)
                    {
                        prompt = totalItems > 0
                            ? $"[E]  {targetMess.ShelfLabel} 정리 중... {pct}% ({returnedItems}/{totalItems})"
                            : $"[E]  {targetMess.ShelfLabel} 정리 중... {pct}%";
                    }
                    else if (pct > 0)
                    {
                        prompt = $"[E]  꾹 눌러 {targetMess.ShelfLabel} 마저 정리하기 ({pct}%)";
                    }
                    else
                    {
                        prompt = $"[E]  꾹 눌러 어질러진 {targetMess.ShelfLabel} 정리하기";
                    }
                    return true;
                }

                case DailyEventInteractKind.FloorDrain:
                {
                    int pct = Mathf.RoundToInt(floodLevel01 * 100f);
                    if (isPlayerHoldingDrain)
                    {
                        prompt = $"[E]  배수구 열림 — 물 빼는 중... (현재 수위 {pct}%)";
                    }
                    else if (floodLevel01 > FloodEmptyThreshold || isRainStormActive)
                    {
                        prompt = $"[E]  꾹 눌러 배수구 열기 (현재 수위 {pct}%)";
                    }
                    else
                    {
                        prompt = "[배수구]  현재 침수 없음 (비 올 때 [E] 꾹 눌러 배수)";
                    }
                    return true;
                }

                case DailyEventInteractKind.Shoplifter:
                    if (!hasShoplifter) return false;
                    prompt = $"[E]  도둑 검거하기! (남은 시간 {Mathf.CeilToInt(shoplifterRemainingSeconds)}초)";
                    return true;

                case DailyEventInteractKind.EmergencyPhone:
                    if (hasArsonist)
                    {
                        prompt = $"[E]  우측 테이블 스마트폰으로 112 신고! (남은 시간 {Mathf.CeilToInt(arsonistRemainingSeconds)}초)";
                    }
                    else if (CanReportArsonist)
                    {
                        prompt = "[E]  우측 테이블 스마트폰으로 112 신고 (방화범 침입 중!)";
                    }
                    else if (IsPoliceHandlingArsonist)
                    {
                        prompt = "[긴급 스마트폰]  112 신고 접수 완료 — 경찰 출동 및 검거 중";
                    }
                    else
                    {
                        prompt = "[긴급 스마트폰]  6일차 방화범 침입 시 [E] 키패드로 112 신고";
                    }
                    return true;

                case DailyEventInteractKind.DiningCheckoutCustomer:
                    for (int i = 0; i < activeDiningCustomers.Count; i++)
                    {
                        ActiveDiningCustomer diner = activeDiningCustomers[i];
                        if (diner.Id == subId && diner.Phase == DiningCustomerPhase.WaitingCheckout)
                        {
                            prompt = $"[E]  취식 손님 결제하기 · {diner.ItemLabel} (+{diner.ItemPriceWon:N0}원)";
                            return true;
                        }
                    }
                    return false;

                default:
                    return false;
            }
        }

        public bool InteractByPlayer(DailyEventInteractKind kind, int subId)
        {
            switch (kind)
            {
                case DailyEventInteractKind.CigarettePack:
                    if (!hasCigaretteOrder)
                    {
                        NotifyFeedback(CommandFeedbackKind.Info, "CIG_NONE", "[담배 진열대] 현재 담배를 찾는 손님이 없습니다.", playSfx: false);
                        return false;
                    }
                    if (subId != requestedCigaretteIndex)
                    {
                        NotifyFeedback(
                            CommandFeedbackKind.RecognitionFailed,
                            "CIG_WRONG",
                            $"[담배 오선택] 손님은 '{CigaretteBrandNames[requestedCigaretteIndex]}'을(를) 요청했습니다!");
                        return false;
                    }
                    playerHeldCigaretteIndex = subId;
                    uiController?.AudioPlayer?.PlaySfx(StoreSfxId.ItemPickupOrPlace);
                    NotifyFeedback(
                        CommandFeedbackKind.Accepted,
                        "CIG_PICKED",
                        $"[담배 픽업] '{CigaretteBrandNames[subId]}'을(를) 집었습니다! 담배 손님을 보고 [E]로 계산·전달하세요.");
                    return true;

                case DailyEventInteractKind.CigaretteCustomer:
                    if (!hasCigaretteOrder) return false;
                    if (playerHeldCigaretteIndex != requestedCigaretteIndex)
                    {
                        NotifyFeedback(
                            CommandFeedbackKind.Info,
                            "CIG_NEED_PICKUP",
                            $"[담배 손님] 먼저 계산대 뒤 담배 진열대에서 '{CigaretteBrandNames[requestedCigaretteIndex]}'을(를) [E]로 꺼내주세요!");
                        return false;
                    }
                    CompleteCigaretteSale(byEmployee: false);
                    return true;

                case DailyEventInteractKind.DiningTrash:
                    return RemoveDiningTrash(subId, byEmployee: false);

                case DailyEventInteractKind.MessyShelf:
                    // 플레이어 매대 정리는 [E] 홀드로 순차 복구 처리 (SetPlayerHoldingMessyShelf)
                    return false;

                case DailyEventInteractKind.FloorDrain:
                    return DrainFloodWater(byEmployee: false);

                case DailyEventInteractKind.Shoplifter:
                    return TryCatchShoplifter(byEmployee: false);

                case DailyEventInteractKind.EmergencyPhone:
                    return OpenEmergencyPhoneKeypad();

                case DailyEventInteractKind.DiningCheckoutCustomer:
                    return TryCheckoutDiningCustomerById(subId, byEmployee: false);

                default:
                    return false;
            }
        }

        // =========================================================================
        // Employee Helper Hooks (for 2~7일차 모든 이벤트 음성/텍스트 지시)
        // =========================================================================

        public bool HasAnyCleanableEvent => activeTrashes.Count > 0 || activeMessyShelves.Count > 0;

        public bool TryGetNearestDiningTrash(Vector3 fromPos, out Vector3 targetPos, out int encodedId)
        {
            targetPos = Vector3.zero;
            encodedId = -1;
            float bestSqr = float.MaxValue;

            for (int i = 0; i < activeTrashes.Count; i++)
            {
                Vector3 approach = activeTrashes[i].CleanApproachPos.sqrMagnitude > 0.001f
                    ? activeTrashes[i].CleanApproachPos
                    : SampleNavMeshOrFallback(activeTrashes[i].Position);
                float sqr = (approach - fromPos).sqrMagnitude;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    targetPos = approach;
                    encodedId = 10000 + activeTrashes[i].Id;
                }
            }

            return encodedId >= 0;
        }

        public bool TryGetNearestMessyShelf(Vector3 fromPos, out Vector3 targetPos, out int encodedId)
        {
            targetPos = Vector3.zero;
            encodedId = -1;
            float bestSqr = float.MaxValue;

            for (int i = 0; i < activeMessyShelves.Count; i++)
            {
                float sqr = (activeMessyShelves[i].Position - fromPos).sqrMagnitude;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    targetPos = SampleNavMeshOrFallback(activeMessyShelves[i].Position);
                    encodedId = 20000 + activeMessyShelves[i].Id;
                }
            }

            return encodedId >= 0;
        }

        public bool TryGetNearestCleanableEvent(Vector3 fromPos, out Vector3 targetPos, out int encodedId)
        {
            targetPos = Vector3.zero;
            encodedId = -1;
            float bestSqr = float.MaxValue;

            for (int i = 0; i < activeTrashes.Count; i++)
            {
                Vector3 approach = activeTrashes[i].CleanApproachPos.sqrMagnitude > 0.001f
                    ? activeTrashes[i].CleanApproachPos
                    : SampleNavMeshOrFallback(activeTrashes[i].Position);
                float sqr = (approach - fromPos).sqrMagnitude;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    targetPos = approach;
                    encodedId = 10000 + activeTrashes[i].Id;
                }
            }

            for (int i = 0; i < activeMessyShelves.Count; i++)
            {
                float sqr = (activeMessyShelves[i].Position - fromPos).sqrMagnitude;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    targetPos = SampleNavMeshOrFallback(activeMessyShelves[i].Position);
                    encodedId = 20000 + activeMessyShelves[i].Id;
                }
            }

            return encodedId >= 0;
        }

        public bool TryCompleteCleanableEventByEmployee(int encodedId)
        {
            if (encodedId >= 20000)
            {
                return RemoveMessyShelf(encodedId - 20000, byEmployee: true);
            }
            if (encodedId >= 10000)
            {
                return RemoveDiningTrash(encodedId - 10000, byEmployee: true);
            }
            return false;
        }

        // =========================================================================
        // Static Placeholder Props (Cigarettes, Drain, Flood Plane, Phone)
        // =========================================================================

        private void EnsureStaticPropsCreated()
        {
            if (propsRoot != null) return;

            GameObject rootObj = new GameObject("Store_DailyEventsProps");
            propsRoot = rootObj.transform;

            // 1. Day 3 Real Back-Wall Cigarette Packs (우측 임시 큐브 대신 계산대 뒤 실제 담배 진열대에 상호작용 연결)
            EnsureBackWallCigarettesBound();

            // 2. Day 5 Floor Drain (hinged industrial galvanized-steel grate near entrance) + Rising URP Water Surface
            Bounds floorBounds = ResolveStoreFloorBounds();
            cachedFloodFloorTopY = floorBounds.max.y;
            floorDrainPos = SampleNavMeshOrFallback(ResolveDoorInsidePosition());
            floorDrainObj = new GameObject("Floor_DrainGrate");
            floorDrainObj.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            floorDrainObj.transform.localScale = Vector3.one;

            GameObject drainGratePrefab = Resources.Load<GameObject>("Tools/Drain/FloorDrainGrate");
            Renderer prefabSteelRend = drainGratePrefab != null ? drainGratePrefab.GetComponentInChildren<Renderer>(true) : null;
            Material airductSteelMat = prefabSteelRend != null ? prefabSteelRend.sharedMaterial : null;

            Material drainSteelMat;
            if (airductSteelMat != null)
            {
                // Airduct 아틀라스 중 여백 없는 순수 아연도금 강철 영역(좌하단 0.03..0.33)만 타일링해 깔끔한 금속 질감 적용
                drainSteelMat = new Material(airductSteelMat) { name = "Runtime_FloorDrainSteel" };
                Vector2 steelScale = new Vector2(0.30f, 0.30f);
                Vector2 steelOffset = new Vector2(0.03f, 0.03f);
                if (drainSteelMat.HasProperty("_BaseMap"))
                {
                    drainSteelMat.SetTextureScale("_BaseMap", steelScale);
                    drainSteelMat.SetTextureOffset("_BaseMap", steelOffset);
                }
                if (drainSteelMat.HasProperty("_BumpMap"))
                {
                    drainSteelMat.SetTextureScale("_BumpMap", steelScale);
                    drainSteelMat.SetTextureOffset("_BumpMap", steelOffset);
                }
                if (drainSteelMat.HasProperty("_MetallicGlossMap"))
                {
                    drainSteelMat.SetTextureScale("_MetallicGlossMap", steelScale);
                    drainSteelMat.SetTextureOffset("_MetallicGlossMap", steelOffset);
                }
                if (drainSteelMat.HasProperty("_OcclusionMap"))
                {
                    drainSteelMat.SetTextureScale("_OcclusionMap", steelScale);
                    drainSteelMat.SetTextureOffset("_OcclusionMap", steelOffset);
                }
                createdMaterials.Add(drainSteelMat);
            }
            else
            {
                drainSteelMat = CreateLitMaterial(new Color(0.36f, 0.40f, 0.44f, 1f));
            }
            Material drainCollarMat = CreateLitMaterial(new Color(0.24f, 0.27f, 0.30f, 1f));
            if (drainCollarMat != null)
            {
                if (drainCollarMat.HasProperty("_Metallic")) drainCollarMat.SetFloat("_Metallic", 0.72f);
                if (drainCollarMat.HasProperty("_Smoothness")) drainCollarMat.SetFloat("_Smoothness", 0.38f);
            }
            Material drainPitWallMat = CreateLitMaterial(new Color(0.09f, 0.10f, 0.12f, 1f));
            if (drainPitWallMat != null && drainPitWallMat.HasProperty("_Smoothness"))
            {
                drainPitWallMat.SetFloat("_Smoothness", 0.08f);
            }
            Material drainPitMat = CreateLitMaterial(new Color(0.020f, 0.024f, 0.030f, 1f));
            if (drainPitMat != null)
            {
                if (drainPitMat.HasProperty("_Metallic")) drainPitMat.SetFloat("_Metallic", 0f);
                if (drainPitMat.HasProperty("_Smoothness")) drainPitMat.SetFloat("_Smoothness", 0.04f);
            }
            Material drainHoleMat = CreateLitMaterial(new Color(0.005f, 0.007f, 0.010f, 1f));
            if (drainHoleMat != null)
            {
                if (drainHoleMat.HasProperty("_Metallic")) drainHoleMat.SetFloat("_Metallic", 0f);
                if (drainHoleMat.HasProperty("_Smoothness")) drainHoleMat.SetFloat("_Smoothness", 0.02f);
            }

            // 무광 어두운 집수정 바닥 + 내부 측벽 + 중앙 원형 배수관 구멍 (뚜껑을 위로 열면 실제 배수구 내부가 보이도록 구성)
            CreateVisualPart("DrainPitFloor", floorDrainObj.transform, new Vector3(0f, 0.002f, 0f), new Vector3(0.72f, 0.004f, 0.72f), drainPitMat);
            CreateVisualPart("DrainPitInnerN", floorDrainObj.transform, new Vector3(0f, 0.008f, 0.345f), new Vector3(0.70f, 0.014f, 0.03f), drainPitWallMat);
            CreateVisualPart("DrainPitInnerS", floorDrainObj.transform, new Vector3(0f, 0.008f, -0.345f), new Vector3(0.70f, 0.014f, 0.03f), drainPitWallMat);
            CreateVisualPart("DrainPitInnerE", floorDrainObj.transform, new Vector3(0.345f, 0.008f, 0f), new Vector3(0.03f, 0.014f, 0.70f), drainPitWallMat);
            CreateVisualPart("DrainPitInnerW", floorDrainObj.transform, new Vector3(-0.345f, 0.008f, 0f), new Vector3(0.03f, 0.014f, 0.70f), drainPitWallMat);

            GameObject pipeCollar = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            pipeCollar.name = "DrainPipeCollar";
            Collider pipeCollarCol = pipeCollar.GetComponent<Collider>();
            if (pipeCollarCol != null) Destroy(pipeCollarCol);
            pipeCollar.transform.SetParent(floorDrainObj.transform, false);
            pipeCollar.transform.localPosition = new Vector3(0f, 0.005f, 0f);
            pipeCollar.transform.localScale = new Vector3(0.38f, 0.004f, 0.38f);
            Renderer pipeCollarRen = pipeCollar.GetComponent<Renderer>();
            if (pipeCollarRen != null && drainCollarMat != null) pipeCollarRen.sharedMaterial = drainCollarMat;

            GameObject pipeHole = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            pipeHole.name = "DrainPipeHole";
            Collider pipeHoleCol = pipeHole.GetComponent<Collider>();
            if (pipeHoleCol != null) Destroy(pipeHoleCol);
            pipeHole.transform.SetParent(floorDrainObj.transform, false);
            pipeHole.transform.localPosition = new Vector3(0f, 0.0065f, 0f);
            pipeHole.transform.localScale = new Vector3(0.28f, 0.004f, 0.28f);
            Renderer pipeHoleRen = pipeHole.GetComponent<Renderer>();
            if (pipeHoleRen != null && drainHoleMat != null)
            {
                pipeHoleRen.sharedMaterial = drainHoleMat;
                pipeHoleRen.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }

            // 형광 노란 큐브 대신 바닥에 자연스럽게 안착되는 다크 스틸 매립 테두리 + 후면(+Z) 경첩 힌지 2기
            CreateVisualPart("DrainFrameN", floorDrainObj.transform, new Vector3(0f, 0.009f, 0.385f), new Vector3(0.84f, 0.016f, 0.065f), drainCollarMat);
            CreateVisualPart("DrainFrameS", floorDrainObj.transform, new Vector3(0f, 0.009f, -0.385f), new Vector3(0.84f, 0.016f, 0.065f), drainCollarMat);
            CreateVisualPart("DrainFrameE", floorDrainObj.transform, new Vector3(0.385f, 0.009f, 0f), new Vector3(0.065f, 0.016f, 0.72f), drainCollarMat);
            CreateVisualPart("DrainFrameW", floorDrainObj.transform, new Vector3(-0.385f, 0.009f, 0f), new Vector3(0.065f, 0.016f, 0.72f), drainCollarMat);
            CreateVisualPart("DrainHingeL", floorDrainObj.transform, new Vector3(-0.22f, 0.019f, 0.365f), new Vector3(0.075f, 0.022f, 0.036f), drainCollarMat);
            CreateVisualPart("DrainHingeR", floorDrainObj.transform, new Vector3(0.22f, 0.019f, 0.365f), new Vector3(0.075f, 0.022f, 0.036f), drainCollarMat);

            // 경첩 기준 피벗 (+Z 힌지 중심으로 위로 +96° 회전하여 자연스럽게 열림)
            GameObject pivotObj = new GameObject("DrainGratePivot");
            pivotObj.transform.SetParent(floorDrainObj.transform, false);
            pivotObj.transform.localPosition = new Vector3(0f, 0.019f, 0.355f);
            floorDrainGratePivot = pivotObj.transform;

            // Airduct BMT PBR 아연도금 강철 머티리얼을 입힌 실제 개방 슬롯형 철제 배수구 그레이팅 뚜껑
            CreateVisualPart("GrateOuterN", floorDrainGratePivot, new Vector3(0f, 0f, -0.025f), new Vector3(0.70f, 0.018f, 0.050f), drainSteelMat);
            CreateVisualPart("GrateOuterS", floorDrainGratePivot, new Vector3(0f, 0f, -0.685f), new Vector3(0.70f, 0.018f, 0.050f), drainSteelMat);
            CreateVisualPart("GrateOuterE", floorDrainGratePivot, new Vector3(0.325f, 0f, -0.355f), new Vector3(0.050f, 0.018f, 0.70f), drainSteelMat);
            CreateVisualPart("GrateOuterW", floorDrainGratePivot, new Vector3(-0.325f, 0f, -0.355f), new Vector3(0.050f, 0.018f, 0.70f), drainSteelMat);
            CreateVisualPart("GrateSpineCenter", floorDrainGratePivot, new Vector3(0f, -0.002f, -0.355f), new Vector3(0.030f, 0.014f, 0.64f), drainCollarMat);
            for (int bar = 0; bar < 8; bar++)
            {
                float zOff = -0.088f - bar * 0.076f;
                CreateVisualPart($"GrateBar_{bar}", floorDrainGratePivot, new Vector3(0f, 0f, zOff), new Vector3(0.62f, 0.016f, 0.030f), drainSteelMat);
            }
            CreateVisualPart("GratePullTab", floorDrainGratePivot, new Vector3(0f, 0.011f, -0.66f), new Vector3(0.11f, 0.006f, 0.026f), drainCollarMat);

            floorDrainObj.transform.SetParent(propsRoot, false);
            floorDrainObj.transform.position = new Vector3(floorDrainPos.x, cachedFloodFloorTopY + 0.002f, floorDrainPos.z);
            AttachInteractCollider(floorDrainObj, DailyEventInteractKind.FloorDrain, 0, new Vector3(1.15f, 0.55f, 1.15f), new Vector3(0f, 0.25f, 0f));

            // URP 물결·빗방울 파문·배수 소용돌이 셰이더 기반 수면 Quad
            floodPlaneObj = GameObject.CreatePrimitive(PrimitiveType.Quad);
            floodPlaneObj.name = "Floor_FloodWaterPlane";
            floodPlaneObj.transform.SetParent(propsRoot, false);
            Collider floodCol = floodPlaneObj.GetComponent<Collider>();
            if (floodCol != null) Destroy(floodCol);
            floodPlaneObj.transform.position = new Vector3(floorBounds.center.x, cachedFloodFloorTopY + 0.012f, floorBounds.center.z);
            floodPlaneObj.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            floodPlaneObj.transform.localScale = new Vector3(Mathf.Max(12f, floorBounds.size.x - 0.16f), Mathf.Max(8f, floorBounds.size.z - 0.16f), 1f);
            floodPlaneRenderer = floodPlaneObj.GetComponent<Renderer>();
            if (floodPlaneRenderer != null)
            {
                floodPlaneRenderer.sharedMaterial = ResolveFloodWaterMaterial();
                floodPlaneRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                floodPlaneRenderer.receiveShadows = true;
            }
            floodPlaneObj.SetActive(false);

            // 3. Day 6 Emergency Smartphone on Right Counter Table (Checkout_2/Counter_Top)
            Vector3 phoneTablePos = ResolveRightCounterSmartphoneAnchor();
            emergencyPhoneObj = new GameObject("Counter_EmergencyPhone");
            emergencyPhoneObj.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            emergencyPhoneObj.transform.localScale = Vector3.one;
            emergencyPhoneScreenMat = null;

            Material beaconMat = CreateLitMaterial(new Color(1.0f, 0.24f, 0.16f, 1f));
            if (beaconMat != null)
            {
                beaconMat.EnableKeyword("_EMISSION");
                if (beaconMat.HasProperty("_EmissionColor"))
                {
                    beaconMat.SetColor("_EmissionColor", new Color(1.4f, 0.25f, 0.12f, 1f));
                }
            }

            GameObject phonePrefab = Resources.Load<GameObject>("Tools/Phone/EmployeePhone");
            if (phonePrefab != null)
            {
                GameObject model = Instantiate(phonePrefab, emergencyPhoneObj.transform, false);
                model.name = "EmergencySmartphoneAsset";
                // 화면(+Z)이 위(+Y)를 향하고, 상단(+Y)이 매장 방향(+Z)을 향하도록 자연스럽게 테이블에 안착
                model.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.Euler(-90f, 174f, 0f));
                model.transform.localScale = Vector3.one;

                Collider[] cols = model.GetComponentsInChildren<Collider>(true);
                for (int i = 0; i < cols.Length; i++)
                {
                    if (cols[i] != null) Destroy(cols[i]);
                }

                Rigidbody[] rbs = model.GetComponentsInChildren<Rigidbody>(true);
                for (int i = 0; i < rbs.Length; i++)
                {
                    if (rbs[i] != null) Destroy(rbs[i]);
                }

                if (TryComputeCombinedRendererBounds(model, out Bounds rawBounds))
                {
                    float horizontalMax = Mathf.Max(rawBounds.size.x, rawBounds.size.z);
                    if (horizontalMax > 0.0001f)
                    {
                        const float targetPhoneLength = 0.22f;
                        model.transform.localScale *= (targetPhoneLength / horizontalMax);
                    }

                    if (TryComputeCombinedRendererBounds(model, out Bounds scaledBounds))
                    {
                        model.transform.localPosition -= new Vector3(
                            scaledBounds.center.x,
                            scaledBounds.min.y - 0.001f,
                            scaledBounds.center.z);
                    }
                }

                MeshRenderer phoneRenderer = model.GetComponentInChildren<MeshRenderer>(true);
                if (phoneRenderer != null)
                {
                    Material[] mats = phoneRenderer.sharedMaterials;
                    if (mats != null && mats.Length >= 2 && mats[1] != null)
                    {
                        Material screenMat = new Material(mats[1]) { name = "Runtime_CounterSmartphoneScreen" };
                        if (screenMat.HasProperty("_BaseMap")) screenMat.SetTexture("_BaseMap", null);
                        if (screenMat.HasProperty("_MainTex")) screenMat.SetTexture("_MainTex", null);
                        if (screenMat.HasProperty("_EmissionMap")) screenMat.SetTexture("_EmissionMap", null);
                        if (screenMat.HasProperty("_Smoothness")) screenMat.SetFloat("_Smoothness", 0.92f);
                        screenMat.EnableKeyword("_EMISSION");
                        createdMaterials.Add(screenMat);

                        mats[1] = screenMat;
                        phoneRenderer.sharedMaterials = mats;
                        emergencyPhoneScreenMat = screenMat;
                    }
                }
            }
            else
            {
                Material phoneBodyMat = CreateLitMaterial(new Color(0.12f, 0.14f, 0.18f, 1f));
                Material phoneScreenMat = CreateLitMaterial(new Color(0.18f, 0.42f, 0.72f, 1f));
                CreateVisualPart("PhoneBody", emergencyPhoneObj.transform, new Vector3(0f, 0.008f, 0f), new Vector3(0.11f, 0.014f, 0.21f), phoneBodyMat);
                CreateVisualPart("PhoneScreen", emergencyPhoneObj.transform, new Vector3(0f, 0.016f, 0f), new Vector3(0.095f, 0.003f, 0.185f), phoneScreenMat);
                emergencyPhoneScreenMat = phoneScreenMat;
            }

            GameObject beacon = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            beacon.name = "PhoneAlertBeacon";
            beacon.transform.SetParent(emergencyPhoneObj.transform, false);
            beacon.transform.localPosition = new Vector3(0f, 0.19f, 0f);
            beacon.transform.localScale = new Vector3(0.075f, 0.075f, 0.075f);
            Collider beaconCol = beacon.GetComponent<Collider>();
            if (beaconCol != null) Destroy(beaconCol);
            emergencyPhoneBeaconRenderer = beacon.GetComponent<Renderer>();
            if (emergencyPhoneBeaconRenderer != null)
            {
                if (beaconMat != null) emergencyPhoneBeaconRenderer.sharedMaterial = beaconMat;
                emergencyPhoneBeaconRenderer.enabled = false;
            }

            emergencyPhoneObj.transform.SetParent(propsRoot, false);
            emergencyPhoneObj.transform.position = phoneTablePos;
            AttachInteractCollider(emergencyPhoneObj, DailyEventInteractKind.EmergencyPhone, 0, new Vector3(0.50f, 0.34f, 0.44f), new Vector3(0f, 0.12f, 0f));
            UpdateEmergencyPhoneScreenVisual(alertPulseOn: false);

            RefreshStaticPropsVisibility();
        }

        private static Vector3 ResolveRightCounterSmartphoneAnchor()
        {
            GameObject rightCounterTop = GameObject.Find("ConvenienceStore_Map/Checkout_2/Counter_Top");
            if (rightCounterTop != null)
            {
                Renderer rend = rightCounterTop.GetComponentInChildren<Renderer>(true);
                if (rend != null)
                {
                    Bounds b = rend.bounds;
                    return new Vector3(
                        b.center.x,
                        b.max.y,
                        Mathf.Lerp(b.min.z, b.max.z, 0.44f));
                }

                Collider col = rightCounterTop.GetComponentInChildren<Collider>(true);
                if (col != null)
                {
                    Bounds b = col.bounds;
                    return new Vector3(
                        b.center.x,
                        b.max.y,
                        Mathf.Lerp(b.min.z, b.max.z, 0.44f));
                }
            }

            return new Vector3(-3.00f, 1.04f, -2.34f);
        }

        private void UpdateEmergencyPhoneScreenVisual(bool alertPulseOn)
        {
            if (emergencyPhoneScreenMat == null) return;

            Color baseCol;
            Color emissiveCol;
            if (CanReportArsonist)
            {
                if (alertPulseOn)
                {
                    baseCol = new Color(0.95f, 0.18f, 0.14f, 1f);
                    emissiveCol = new Color(1.45f, 0.18f, 0.12f, 1f);
                }
                else
                {
                    baseCol = new Color(0.88f, 0.56f, 0.14f, 1f);
                    emissiveCol = new Color(1.15f, 0.68f, 0.16f, 1f);
                }
            }
            else if (IsPoliceHandlingArsonist)
            {
                baseCol = new Color(0.16f, 0.54f, 0.88f, 1f);
                emissiveCol = new Color(0.20f, 0.72f, 1.05f, 1f);
            }
            else
            {
                // 검은 카운터 위에서도 또렷하게 식별되는 은은한 스마트폰 대기 화면 광원
                baseCol = new Color(0.14f, 0.28f, 0.46f, 1f);
                emissiveCol = new Color(0.16f, 0.42f, 0.74f, 1f);
            }

            if (emergencyPhoneScreenMat.HasProperty("_BaseColor"))
            {
                emergencyPhoneScreenMat.SetColor("_BaseColor", baseCol);
            }
            if (emergencyPhoneScreenMat.HasProperty("_Color"))
            {
                emergencyPhoneScreenMat.SetColor("_Color", baseCol);
            }
            if (emergencyPhoneScreenMat.HasProperty("_EmissionColor"))
            {
                emergencyPhoneScreenMat.SetColor("_EmissionColor", emissiveCol);
            }
        }

        private Material ResolveFloodWaterMaterial()
        {
            Material resMat = Resources.Load<Material>("Weather/Mat_StoreFloodWater");
            if (resMat != null && resMat.shader != null)
            {
                return resMat;
            }

            Shader waterShader =
                Resources.Load<Shader>("Weather/URP_StoreFloodWater") ??
                Shader.Find("ConvenienceStore/URP_StoreFloodWater");
            if (waterShader != null)
            {
                Material mat = new Material(waterShader) { name = "Runtime_StoreFloodWater" };
                createdMaterials.Add(mat);
                return mat;
            }

            return CreateTransparentWaterMaterial(new Color(0.16f, 0.52f, 0.78f, 0.48f));
        }

        private void EnsureBackWallCigarettesBound()
        {
            GameObject mapRoot = GameObject.Find("ConvenienceStore_Map");
            if (mapRoot == null) return;

            if (hasBoundBackWallCigarettes && availableCigaretteBrands.Count > 0)
            {
                EnsureTobaccoRackCollisionBlocker(mapRoot, null);
                return;
            }

            availableCigaretteBrands.Clear();
            cigaretteBrandShelfPositions.Clear();
            HashSet<int> brandSet = new HashSet<int>();
            List<Transform> packTransforms = new List<Transform>();
            Vector3 counterRefPos = new Vector3(-5.25f, 1.50f, -3.50f);

            Transform populated = mapRoot.transform.Find("Store_StockItems_Populated");
            if (populated != null)
            {
                CollectCigaretteGroupChildren(populated.Find("Checkout1_Cigarettes"), packTransforms);
                CollectCigaretteGroupChildren(populated.Find("Checkout2_Cigarettes"), packTransforms);
            }

            if (packTransforms.Count == 0)
            {
                // Populator 이전 기본 씬의 Tobacco_Pack 직접 탐색 폴백
                Transform[] all = mapRoot.GetComponentsInChildren<Transform>(false);
                for (int i = 0; i < all.Length; i++)
                {
                    if (all[i] != null &&
                        (all[i].name.IndexOf("Tobacco_Pack", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         all[i].name.IndexOf("CigPack", StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        packTransforms.Add(all[i]);
                    }
                }
            }

            for (int i = 0; i < packTransforms.Count; i++)
            {
                Transform packTr = packTransforms[i];
                if (packTr == null || !packTr.gameObject.activeInHierarchy) continue;

                int brandIdx = DetectCigaretteBrandIndex(packTr.gameObject, i);
                brandSet.Add(brandIdx);

                Vector3 packWorldPos = TryComputeRendererBounds(packTr.gameObject, out Bounds b)
                    ? b.center
                    : packTr.position;
                if (!cigaretteBrandShelfPositions.TryGetValue(brandIdx, out Vector3 prevBestPos) ||
                    (packWorldPos - counterRefPos).sqrMagnitude < (prevBestPos - counterRefPos).sqrMagnitude)
                {
                    cigaretteBrandShelfPositions[brandIdx] = packWorldPos;
                }

                DailyEventInteractableMarker marker = packTr.GetComponent<DailyEventInteractableMarker>();
                if (marker == null) marker = packTr.gameObject.AddComponent<DailyEventInteractableMarker>();
                marker.Kind = DailyEventInteractKind.CigarettePack;
                marker.SubId = brandIdx;
                marker.enabled = true;

                // 기존 콜라이더가 없거나 너무 작을 경우 조준하기 편한 트리거 박스 부여
                BoxCollider box = packTr.GetComponent<BoxCollider>();
                if (box == null)
                {
                    box = packTr.gameObject.AddComponent<BoxCollider>();
                    if (TryComputeRendererBounds(packTr.gameObject, out Bounds worldBounds))
                    {
                        Vector3 localCenter = packTr.InverseTransformPoint(worldBounds.center);
                        Vector3 lossy = packTr.lossyScale;
                        float sx = Mathf.Abs(lossy.x) > 0.001f ? Mathf.Abs(lossy.x) : 1f;
                        float sy = Mathf.Abs(lossy.y) > 0.001f ? Mathf.Abs(lossy.y) : 1f;
                        float sz = Mathf.Abs(lossy.z) > 0.001f ? Mathf.Abs(lossy.z) : 1f;
                        box.center = localCenter;
                        box.size = new Vector3(
                            Mathf.Max(worldBounds.size.x + 0.05f, 0.14f) / sx,
                            Mathf.Max(worldBounds.size.y + 0.05f, 0.18f) / sy,
                            Mathf.Max(worldBounds.size.z + 0.08f, 0.14f) / sz);
                    }
                    else
                    {
                        box.center = new Vector3(0f, 0.10f, 0f);
                        box.size = new Vector3(0.18f, 0.22f, 0.16f);
                    }
                    box.isTrigger = true;
                }
            }

            foreach (int b in brandSet)
            {
                availableCigaretteBrands.Add(b);
            }
            availableCigaretteBrands.Sort();
            hasBoundBackWallCigarettes = packTransforms.Count > 0;

            EnsureTobaccoRackCollisionBlocker(mapRoot, packTransforms);
        }

        /// <summary>
        /// 계산대 뒤 담배 진열대(Tobacco_Cabinet) 및 뒷벽 사이 빈 공간으로 플레이어가 들어가
        /// 담배 모델과 겹치는 현상을 방지하는 단단한 비트리거 충돌 벽을 보장한다.
        /// (DailyEventInteractableMarker가 없으므로 [E] 담배 조준 레이캐스트는 그대로 통과한다.)
        /// </summary>
        private static void EnsureTobaccoRackCollisionBlocker(GameObject mapRoot, List<Transform> packTransforms)
        {
            if (mapRoot == null) return;

            Transform existing = mapRoot.transform.Find("TobaccoRack_PlayerBlocker");
            if (existing != null)
            {
                BoxCollider existingBox = existing.GetComponent<BoxCollider>();
                if (existingBox != null && existingBox.enabled && !existingBox.isTrigger)
                {
                    return;
                }
            }

            bool hasBounds = false;
            Bounds combined = default;

            Transform[] allTransforms = mapRoot.GetComponentsInChildren<Transform>(false);
            for (int i = 0; i < allTransforms.Length; i++)
            {
                Transform tr = allTransforms[i];
                if (tr == null) continue;
                if (string.Equals(tr.name, "Tobacco_Cabinet", StringComparison.OrdinalIgnoreCase))
                {
                    if (TryComputeRendererBounds(tr.gameObject, out Bounds cabBounds))
                    {
                        if (!hasBounds) { combined = cabBounds; hasBounds = true; }
                        else combined.Encapsulate(cabBounds);
                    }
                }
            }

            if (packTransforms != null)
            {
                for (int i = 0; i < packTransforms.Count; i++)
                {
                    Transform packTr = packTransforms[i];
                    if (packTr != null && TryComputeRendererBounds(packTr.gameObject, out Bounds packBounds))
                    {
                        if (!hasBounds) { combined = packBounds; hasBounds = true; }
                        else combined.Encapsulate(packBounds);
                    }
                }
            }

            if (!hasBounds) return;

            float minX = combined.min.x - 0.08f;
            float maxX = combined.max.x + 0.08f;
            float minZ = combined.min.z - 0.30f;
            // 플레이어 스폰 Z(-3.08) 및 반경(0.30 + skin 0.03)과 겹치지 않으면서 담배 팩 앞면(-3.43)에서 깔끔하게 차단
            float maxZ = Mathf.Min(Mathf.Max(combined.max.z, -3.45f), -3.43f);

            Transform arch = mapRoot.transform.Find("Architecture");
            if (arch != null)
            {
                Transform backWall = arch.Find("Back_Wall");
                if (backWall != null && TryComputeRendererBounds(backWall.gameObject, out Bounds backBounds))
                {
                    minZ = Mathf.Min(minZ, backBounds.max.z - 0.04f);
                }

                Transform leftWall = arch.Find("Left_Wall");
                if (leftWall != null && TryComputeRendererBounds(leftWall.gameObject, out Bounds leftBounds))
                {
                    if (minX - leftBounds.max.x < 0.70f)
                    {
                        minX = Mathf.Min(minX, leftBounds.max.x - 0.02f);
                    }
                }
            }

            float minY = 0f;
            float maxY = Mathf.Max(combined.max.y + 0.15f, 2.55f);

            GameObject blockerObj = existing != null ? existing.gameObject : new GameObject("TobaccoRack_PlayerBlocker");
            blockerObj.layer = 0;
            blockerObj.transform.SetParent(mapRoot.transform, false);
            blockerObj.transform.SetPositionAndRotation(
                new Vector3((minX + maxX) * 0.5f, (minY + maxY) * 0.5f, (minZ + maxZ) * 0.5f),
                Quaternion.identity);
            blockerObj.transform.localScale = Vector3.one;

            BoxCollider col = blockerObj.GetComponent<BoxCollider>();
            if (col == null) col = blockerObj.AddComponent<BoxCollider>();
            col.isTrigger = false;
            col.enabled = true;
            col.center = Vector3.zero;
            col.size = new Vector3(
                Mathf.Max(0.20f, maxX - minX),
                Mathf.Max(1.00f, maxY - minY),
                Mathf.Max(0.15f, maxZ - minZ));
        }

        private Vector3 ResolveCigarettePointTarget(int brandIndex)
        {
            if (cigaretteBrandShelfPositions.TryGetValue(brandIndex, out Vector3 packPos))
            {
                return packPos;
            }
            return new Vector3(-5.25f, 1.55f, -3.70f);
        }

        private static void CollectCigaretteGroupChildren(Transform group, List<Transform> dest)
        {
            if (group == null) return;
            for (int i = 0; i < group.childCount; i++)
            {
                Transform child = group.GetChild(i);
                if (child != null && child.gameObject.activeInHierarchy)
                {
                    dest.Add(child);
                }
            }
        }

        private static int DetectCigaretteBrandIndex(GameObject packObj, int fallbackIdx)
        {
            Renderer rend = packObj != null ? packObj.GetComponentInChildren<Renderer>(false) : null;
            Material mat = rend != null ? rend.sharedMaterial : null;
            if (mat != null)
            {
                string matName = mat.name ?? string.Empty;
                int markerPos = matName.IndexOf("CigPack_", StringComparison.OrdinalIgnoreCase);
                if (markerPos >= 0)
                {
                    int digitPos = markerPos + "CigPack_".Length;
                    if (digitPos < matName.Length && char.IsDigit(matName[digitPos]))
                    {
                        int parsed = matName[digitPos] - '0';
                        if (parsed >= 0 && parsed < CigaretteBrandNames.Length)
                        {
                            return parsed;
                        }
                    }
                }

                Color c = mat.HasProperty("_BaseColor")
                    ? mat.GetColor("_BaseColor")
                    : (mat.HasProperty("_Color") ? mat.color : Color.clear);
                if (c.a > 0.01f)
                {
                    int bestIdx = 0;
                    float bestDist = float.MaxValue;
                    for (int i = 0; i < CigaretteBrandColors.Length; i++)
                    {
                        Color target = CigaretteBrandColors[i];
                        float dr = c.r - target.r;
                        float dg = c.g - target.g;
                        float db = c.b - target.b;
                        float dist = dr * dr + dg * dg + db * db;
                        if (dist < bestDist)
                        {
                            bestDist = dist;
                            bestIdx = i;
                        }
                    }
                    return bestIdx;
                }
            }

            return Mathf.Abs(fallbackIdx) % CigaretteBrandNames.Length;
        }

        private void RefreshStaticPropsVisibility()
        {
            if (!hasBoundBackWallCigarettes)
            {
                EnsureBackWallCigarettesBound();
            }

            bool isWeatherRaining = uiController != null && uiController.IsRainWeather;
            bool showDrain = currentDay >= 5 || isRainStormActive || isWeatherRaining || floodLevel01 > 0.01f;
            if (floorDrainObj != null && floorDrainObj.activeSelf != showDrain)
            {
                floorDrainObj.SetActive(showDrain);
            }

            bool showPhone = currentDay >= 6 || hasArsonist || arsonistObj != null;
            if (emergencyPhoneObj != null && emergencyPhoneObj.activeSelf != showPhone)
            {
                emergencyPhoneObj.SetActive(showPhone);
            }
        }

        // =========================================================================
        // Active Event HUD Status Banner
        // =========================================================================

        private void EnsureAlertBanner()
        {
            if (alertBannerObj != null && alertBannerText != null) return;

            GameObject canvasObj = GameObject.Find("ManualInteractCanvas");
            if (canvasObj == null)
            {
                canvasObj = new GameObject("DailyEventAlertCanvas");
                Canvas c = canvasObj.AddComponent<Canvas>();
                c.renderMode = RenderMode.ScreenSpaceOverlay;
                c.sortingOrder = 66;
                CanvasScaler scaler = canvasObj.AddComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920f, 1080f);
                scaler.matchWidthOrHeight = 0.5f;
            }

            alertBannerObj = new GameObject("DailyEventAlertBanner", typeof(RectTransform), typeof(Image));
            alertBannerObj.transform.SetParent(canvasObj.transform, false);
            alertBannerBg = alertBannerObj.GetComponent<Image>();
            alertBannerBg.color = new Color(0.10f, 0.12f, 0.18f, 0.90f);
            alertBannerBg.raycastTarget = false;

            RectTransform rt = alertBannerObj.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 1f);
            rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0f, -18f);
            rt.sizeDelta = new Vector2(980f, 56f);

            GameObject txtObj = new GameObject("AlertText", typeof(RectTransform), typeof(Text));
            txtObj.transform.SetParent(alertBannerObj.transform, false);
            RectTransform txtRt = txtObj.GetComponent<RectTransform>();
            txtRt.anchorMin = Vector2.zero;
            txtRt.anchorMax = Vector2.one;
            txtRt.offsetMin = new Vector2(16f, 6f);
            txtRt.offsetMax = new Vector2(-16f, -6f);

            alertBannerText = txtObj.GetComponent<Text>();
            Text sample = canvasObj.GetComponentInChildren<Text>(true);
            alertBannerText.font = sample != null && sample.font != null
                ? sample.font
                : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            alertBannerText.fontSize = 20;
            alertBannerText.alignment = TextAnchor.MiddleCenter;
            alertBannerText.color = Color.white;
            alertBannerText.raycastTarget = false;
            alertBannerObj.SetActive(false);
        }

        private void UpdateAlertBanner()
        {
            if (!showTopEventBanner)
            {
                if (alertBannerObj != null && alertBannerObj.activeSelf)
                {
                    alertBannerObj.SetActive(false);
                }
                return;
            }

            statusBuilder.Clear();
            bool urgent = false;

            if (isAuditorActive)
            {
                statusBuilder.Append(auditorPhase == AuditorPhase.Entering
                    ? "[감사관 입장 중: 제한시간 0.6x · 패널티 1.5x]  "
                    : "[감사관 점검중: 제한시간 0.6x · 패널티 1.5x]  ");
            }
            if (hasArsonist)
            {
                urgent = true;
                statusBuilder.Append($"[방화범! 우측 테이블 스마트폰[E]→112 / 알바 '신고해' {Mathf.CeilToInt(arsonistRemainingSeconds)}초]  ");
            }
            else if (arsonistObj != null && arsonistPhase == ArsonistPhase.EnteringStore)
            {
                urgent = true;
                statusBuilder.Append("[방화범 침입 중! 우측 테이블 스마트폰[E]→112]  ");
            }
            else if (arsonistObj != null && arsonistPhase == ArsonistPhase.PoliceResponding)
            {
                statusBuilder.Append("[112 신고 완료! 경찰관 출동 중...]  ");
            }
            else if (arsonistObj != null && arsonistPhase == ArsonistPhase.PoliceArresting)
            {
                statusBuilder.Append("[경찰 검거! 방화범 제압 중]  ");
            }
            else if (arsonistObj != null && arsonistPhase == ArsonistPhase.PoliceEscortingOut)
            {
                statusBuilder.Append("[경찰이 방화범을 매장 밖으로 연행 중]  ");
            }
            if (hasShoplifter)
            {
                urgent = true;
                statusBuilder.Append($"[도둑! [E]검거 {Mathf.CeilToInt(shoplifterRemainingSeconds)}초]  ");
            }
            else if (shoplifterObj != null &&
                     (shoplifterPhase == ShoplifterPhase.EnteringToShelf || shoplifterPhase == ShoplifterPhase.Scouting))
            {
                statusBuilder.Append(shoplifterPhase == ShoplifterPhase.Scouting
                    ? "[수상한 손님 두리번거리는 중]  "
                    : "[수상한 손님 입장 중]  ");
            }
            if (isRainStormActive || floodLevel01 > FloodEmptyThreshold)
            {
                if (floodLevel01 >= floodCustomerEvictThreshold) urgent = true;
                string drainState = IsFloorDrainOpen ? "배수 중!" : "배수구[E] 홀드";
                statusBuilder.Append($"[침수 {Mathf.RoundToInt(floodLevel01 * 100f)}% ({drainState})]  ");
            }
            if (hasCigaretteOrder)
            {
                string brand = CigaretteBrandNames[requestedCigaretteIndex];
                statusBuilder.Append($"[담배 '{brand}' {Mathf.CeilToInt(cigaretteRemainingSeconds)}초]  ");
            }
            else if (cigaretteCustomerObj != null && cigarettePhase == CigaretteCustomerPhase.WalkingToCounter)
            {
                statusBuilder.Append("[담배 손님 입장 중]  ");
            }
            // 바닥 오염 남은 시간은 상단 배너가 아니라 각 오염 지대 공중의 월드 텍스트로 표시한다.
            if (activeSpillCustomers.Count > 0 && (cleanlinessController == null || cleanlinessController.ActiveSpillCount == 0))
            {
                int enteringSpill = 0;
                for (int i = 0; i < activeSpillCustomers.Count; i++)
                {
                    if (activeSpillCustomers[i].Phase == SpillCustomerPhase.WalkingToDrop) enteringSpill++;
                }
                if (enteringSpill > 0)
                {
                    statusBuilder.Append("[손님 입장 중]  ");
                }
            }
            if (activeDiningCustomers.Count > 0)
            {
                int waitingPay = 0;
                int activeCount = 0;
                for (int i = 0; i < activeDiningCustomers.Count; i++)
                {
                    if (activeDiningCustomers[i].Phase == DiningCustomerPhase.WaitingCheckout) waitingPay++;
                    if (activeDiningCustomers[i].Phase != DiningCustomerPhase.Leaving) activeCount++;
                }
                if (waitingPay > 0)
                {
                    statusBuilder.Append($"[취식 손님 결제 대기 {waitingPay}명]  ");
                }
                else if (activeCount > 0)
                {
                    statusBuilder.Append($"[취식 손님 {activeCount}명]  ");
                }
            }
            if (activeTrashes.Count > 0)
            {
                statusBuilder.Append($"[쓰레기 {activeTrashes.Count}곳]  ");
            }
            if (activeTroublemakers.Count > 0)
            {
                int activeMessers = 0;
                for (int i = 0; i < activeTroublemakers.Count; i++)
                {
                    if (activeTroublemakers[i].Phase != TroublemakerPhase.Fleeing) activeMessers++;
                }
                if (activeMessers > 0)
                {
                    statusBuilder.Append("[진상 손님 침입!]  ");
                }
            }
            if (activeMessyShelves.Count > 0)
            {
                statusBuilder.Append($"[매대난장판 {activeMessyShelves.Count}곳]  ");
            }

            if (statusBuilder.Length == 0)
            {
                if (alertBannerObj != null && alertBannerObj.activeSelf)
                {
                    alertBannerObj.SetActive(false);
                }
                return;
            }

            EnsureAlertBanner();
            if (alertBannerObj == null || alertBannerText == null) return;

            alertBannerText.text = statusBuilder.ToString().TrimEnd();
            if (alertBannerBg != null)
            {
                alertBannerBg.color = urgent
                    ? new Color(0.68f, 0.10f, 0.12f, 0.94f)
                    : (isAuditorActive
                        ? new Color(0.42f, 0.24f, 0.06f, 0.92f)
                        : new Color(0.08f, 0.16f, 0.26f, 0.90f));
            }
            if (!alertBannerObj.activeSelf)
            {
                alertBannerObj.SetActive(true);
            }
        }

        // =========================================================================
        // Helpers (Scene Landmarks, Materials, Visual Builders, Penalties)
        // =========================================================================

        private float ApplyEventReputationPenalty(string reasonCategory, float basePoints)
        {
            float effectivePoints = Mathf.Max(1f, Mathf.Round(basePoints * DailyEventRules.GetPenaltyMultiplier(isAuditorActive)));
            uiController?.NotifyEventReputationPenalty(reasonCategory, effectivePoints);
            return effectivePoints;
        }

        private void NotifyFeedback(CommandFeedbackKind kind, string code, string message, bool playSfx = true)
        {
            uiController?.PushCommandFeedback(
                new VoiceCommandFeedback(kind, string.Empty, code, message),
                playFeedbackSfx: playSfx);
        }

        private static readonly FieldInfo RosterPrefabsField =
            typeof(NpcCharacterRoster).GetField("characterPrefabs", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo RosterAnimatorField =
            typeof(NpcCharacterRoster).GetField("animatorController", BindingFlags.Instance | BindingFlags.NonPublic);

        private Vector3 ResolveDoorThresholdPosition()
        {
            GameObject mapRoot = GameObject.Find("ConvenienceStore_Map");
            if (mapRoot != null)
            {
                Transform doorTr = mapRoot.transform.Find("Storefront/Door_Threshold");
                if (doorTr != null)
                {
                    return new Vector3(doorTr.position.x, 0f, doorTr.position.z);
                }
            }
            return new Vector3(5.2f, 0f, 4.95f);
        }

        private Vector3 ResolveDoorOutwardDirection()
        {
            Vector3 doorPos = ResolveDoorThresholdPosition();
            Bounds floorBounds = ResolveStoreFloorBounds();
            float dz = doorPos.z - floorBounds.center.z;
            return dz >= 0f ? Vector3.forward : Vector3.back;
        }

        private Vector3 ResolveDoorInsidePosition()
        {
            Vector3 doorPos = ResolveDoorThresholdPosition();
            Vector3 outward = ResolveDoorOutwardDirection();
            return doorPos - outward * 1.15f;
        }

        private Vector3 ResolveDoorOutsideSpawnPosition()
        {
            Vector3 doorPos = ResolveDoorThresholdPosition();
            Vector3 outward = ResolveDoorOutwardDirection();
            float lateral = Random.Range(-1.4f, 1.4f);
            Vector3 desired = doorPos + outward * 2.05f + new Vector3(lateral, 0f, 0f);
            return SampleNavMeshOrFallback(desired);
        }

        private Vector3 ResolveDoorExitOutsidePosition()
        {
            Vector3 doorPos = ResolveDoorThresholdPosition();
            Vector3 outward = ResolveDoorOutwardDirection();
            float lateral = Random.value < 0.5f ? -2.2f : 2.2f;
            Vector3 desired = doorPos + outward * 2.35f + new Vector3(lateral, 0f, 0f);
            return SampleNavMeshOrFallback(desired);
        }

        private Vector3[] ComputeEntrancePath(Vector3 startPos, Vector3 finalTarget)
        {
            Vector3 doorPos = ResolveDoorThresholdPosition();
            Vector3 outward = ResolveDoorOutwardDirection();
            bool startsOutside = Vector3.Dot(startPos - doorPos, outward) > -0.35f;
            if (!startsOutside)
            {
                return ComputeNavPathCorners(startPos, finalTarget);
            }

            Vector3 doorInside = SampleNavMeshOrFallback(ResolveDoorInsidePosition());
            return CombineNavPaths(
                ComputeNavPathCorners(startPos, doorInside),
                ComputeNavPathCorners(doorInside, finalTarget));
        }

        private Vector3[] ComputeExitPath(Vector3 currentPos)
        {
            Vector3 doorPos = ResolveDoorThresholdPosition();
            Vector3 outward = ResolveDoorOutwardDirection();
            Vector3 exitOutside = ResolveDoorExitOutsidePosition();

            bool alreadyOutside = Vector3.Dot(currentPos - doorPos, outward) > -0.35f;
            if (alreadyOutside)
            {
                return ComputeNavPathCorners(currentPos, exitOutside);
            }

            Vector3 doorInside = SampleNavMeshOrFallback(ResolveDoorInsidePosition());
            return CombineNavPaths(
                ComputeNavPathCorners(currentPos, doorInside),
                ComputeNavPathCorners(doorInside, exitOutside));
        }

        private static Vector3[] CombineNavPaths(Vector3[] first, Vector3[] second)
        {
            List<Vector3> merged = new List<Vector3>(
                (first != null ? first.Length : 0) + (second != null ? second.Length : 0));

            AppendCornersDeduplicated(merged, first);
            AppendCornersDeduplicated(merged, second);
            return merged.ToArray();
        }

        private static void AppendCornersDeduplicated(List<Vector3> dest, Vector3[] source)
        {
            if (source == null) return;
            for (int i = 0; i < source.Length; i++)
            {
                Vector3 c = new Vector3(source[i].x, 0f, source[i].z);
                if (dest.Count > 0)
                {
                    Vector3 prev = dest[dest.Count - 1];
                    float dx = c.x - prev.x;
                    float dz = c.z - prev.z;
                    if (dx * dx + dz * dz < 0.0225f) continue;
                }
                dest.Add(c);
            }
        }

        private static float ComputePathLength(Vector3[] corners, int fromIndex, Vector3 currentPos)
        {
            if (corners == null || corners.Length == 0 || fromIndex >= corners.Length) return 0f;

            float total = 0f;
            Vector3 prev = new Vector3(currentPos.x, 0f, currentPos.z);
            for (int i = Mathf.Max(0, fromIndex); i < corners.Length; i++)
            {
                Vector3 next = new Vector3(corners[i].x, 0f, corners[i].z);
                total += Vector3.Distance(prev, next);
                prev = next;
            }
            return total;
        }

        private static void RotateYawToward(Transform tr, Vector3 targetPos, float maxDegreesDelta)
        {
            if (tr == null) return;
            Vector3 dir = targetPos - tr.position;
            dir.y = 0f;
            if (dir.sqrMagnitude <= 0.0004f) return;
            Quaternion goal = Quaternion.LookRotation(dir.normalized, Vector3.up);
            tr.rotation = Quaternion.RotateTowards(tr.rotation, goal, maxDegreesDelta);
        }

        private static void DisableEventInteractCollider(GameObject target)
        {
            if (target == null) return;
            BoxCollider col = target.GetComponent<BoxCollider>();
            if (col != null) col.enabled = false;
            DailyEventInteractableMarker marker = target.GetComponent<DailyEventInteractableMarker>();
            if (marker != null) marker.enabled = false;
        }

        private List<DiningSeatSlot> ResolveDiningSeatSlots()
        {
            List<DiningSeatSlot> result = new List<DiningSeatSlot>(5);
            GameObject mapRoot = GameObject.Find("ConvenienceStore_Map");
            Transform tableTr = mapRoot != null ? mapRoot.transform.Find("Table_and_Stools") : null;
            if (tableTr != null)
            {
                Transform wallTableTr = tableTr.Find("Wall_Table");
                Renderer wallRend = wallTableTr != null ? wallTableTr.GetComponent<Renderer>() : null;
                if (wallRend != null)
                {
                    Bounds wallBounds = wallRend.bounds;

                    // 전자레인지·온수기 영역 수집 (테이블 끝 기기와 음식/쓰레기 겹침 방지)
                    List<Bounds> applianceBounds = new List<Bounds>(3);
                    for (int i = 0; i < tableTr.childCount; i++)
                    {
                        Transform child = tableTr.GetChild(i);
                        if (child == null) continue;
                        if (child.name.StartsWith("Microwave", StringComparison.Ordinal) ||
                            child.name.StartsWith("HotWater", StringComparison.Ordinal))
                        {
                            Renderer r = child.GetComponentInChildren<Renderer>(true);
                            if (r != null) applianceBounds.Add(r.bounds);
                        }
                    }

                    List<Bounds> stoolBoundsList = new List<Bounds>(5);
                    for (int i = 0; i < tableTr.childCount; i++)
                    {
                        Transform child = tableTr.GetChild(i);
                        if (child == null || child.name != "Stool_Seat") continue;
                        Renderer r = child.GetComponent<Renderer>();
                        if (r != null) stoolBoundsList.Add(r.bounds);
                    }

                    stoolBoundsList.Sort((a, b) => a.center.z.CompareTo(b.center.z));

                    for (int i = 0; i < stoolBoundsList.Count; i++)
                    {
                        Bounds sb = stoolBoundsList[i];
                        Vector3 toTable = new Vector3(wallBounds.center.x - sb.center.x, 0f, 0f);
                        Vector3 facingDir = toTable.sqrMagnitude > 0.001f ? toTable.normalized : Vector3.right;

                        float tableZ = Mathf.Clamp(sb.center.z, wallBounds.min.z + 0.30f, wallBounds.max.z - 0.30f);
                        bool blockedByAppliance = false;
                        for (int a = 0; a < applianceBounds.Count; a++)
                        {
                            Bounds ab = applianceBounds[a];
                            if (tableZ >= ab.min.z - 0.18f && tableZ <= ab.max.z + 0.18f)
                            {
                                blockedByAppliance = true;
                                break;
                            }
                        }
                        if (blockedByAppliance) continue;

                        float tableX = wallBounds.center.x - facingDir.x * (wallBounds.extents.x * 0.12f);
                        Vector3 tableFoodPos = new Vector3(tableX, wallBounds.max.y, tableZ);
                        Vector3 approachPos = SampleNavMeshOrFallback(new Vector3(sb.center.x - facingDir.x * 0.72f, 0f, sb.center.z));

                        result.Add(new DiningSeatSlot
                        {
                            Index = result.Count,
                            SeatPos = new Vector3(sb.center.x, 0f, sb.center.z),
                            StoolTopY = sb.max.y,
                            ApproachPos = approachPos,
                            FacingDir = facingDir,
                            TableFoodPos = tableFoodPos
                        });
                    }
                }
            }

            if (result.Count == 0)
            {
                Vector3 fallbackTable = new Vector3(8.15f, 0.90f, 0.5f);
                result.Add(new DiningSeatSlot
                {
                    Index = 0,
                    SeatPos = new Vector3(7.45f, 0f, 0.5f),
                    StoolTopY = 0.58f,
                    ApproachPos = SampleNavMeshOrFallback(new Vector3(6.75f, 0f, 0.5f)),
                    FacingDir = Vector3.right,
                    TableFoodPos = fallbackTable
                });
            }

            return result;
        }

        private NpcCharacterRoster ResolveCharacterRoster()
        {
            if (cachedRoster != null) return cachedRoster;
            if (npcPopulation == null) npcPopulation = FindAnyObjectByType<NpcPopulationController>();
            if (npcPopulation != null)
            {
                FieldInfo rosterField = typeof(NpcPopulationController).GetField(
                    "characterRoster",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                if (rosterField != null)
                {
                    cachedRoster = rosterField.GetValue(npcPopulation) as NpcCharacterRoster;
                }
            }
            return cachedRoster;
        }

        private GameObject SpawnAnimatedEventCustomer(
            string objName,
            Vector3 position,
            out NpcCharacterAnimation anim,
            string[] preferredPrefabNames = null,
            Color? overheadBadgeColor = null,
            bool addClipboard = false)
        {
            anim = null;
            NpcCharacterRoster roster = ResolveCharacterRoster();
            if (roster != null && roster.Count > 0)
            {
                GameObject root = new GameObject(objName);
                root.transform.SetParent(propsRoot, false);
                root.transform.position = position;

                if (preferredPrefabNames != null && preferredPrefabNames.Length > 0)
                {
                    anim = TrySpawnPreferredRosterPrefab(roster, root.transform, preferredPrefabNames);
                }

                if (anim == null)
                {
                    anim = roster.ApplyRandom(root.transform, null);
                }

                if (anim != null)
                {
                    DisableImportedNpcBehaviours(root);
                    if (showCustomerOverheadMarkers && overheadBadgeColor.HasValue)
                    {
                        CreateOverheadBadge(root.transform, overheadBadgeColor.Value);
                    }
                    if (addClipboard)
                    {
                        AttachClipboardProp(root.transform, anim);
                    }
                    return root;
                }

                Destroy(root);
            }

            return BuildDemoNpcVisual(
                objName,
                position,
                new Color(0.24f, 0.52f, 0.80f, 1f),
                overheadBadgeColor ?? new Color(0.95f, 0.82f, 0.68f, 1f),
                addWarningBeacon: showCustomerOverheadMarkers && overheadBadgeColor.HasValue,
                addClipboard: addClipboard);
        }

        private static NpcCharacterAnimation TrySpawnPreferredRosterPrefab(
            NpcCharacterRoster roster,
            Transform owner,
            string[] preferredNames)
        {
            if (roster == null || owner == null || preferredNames == null || preferredNames.Length == 0)
            {
                return null;
            }

            GameObject[] prefabs = RosterPrefabsField?.GetValue(roster) as GameObject[];
            RuntimeAnimatorController controller = RosterAnimatorField?.GetValue(roster) as RuntimeAnimatorController;
            if (prefabs == null || prefabs.Length == 0 || controller == null)
            {
                return null;
            }

            GameObject chosen = null;
            for (int p = 0; p < preferredNames.Length && chosen == null; p++)
            {
                string pref = preferredNames[p];
                if (string.IsNullOrEmpty(pref)) continue;

                List<GameObject> tierMatches = new List<GameObject>(2);
                for (int i = 0; i < prefabs.Length; i++)
                {
                    GameObject src = prefabs[i];
                    if (src == null) continue;

                    Animator srcAnim = src.GetComponentInChildren<Animator>(true);
                    if (srcAnim == null || srcAnim.avatar == null || !srcAnim.avatar.isHuman || !srcAnim.avatar.isValid)
                    {
                        continue;
                    }

                    if (src.name.IndexOf(pref, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        tierMatches.Add(src);
                    }
                }

                if (tierMatches.Count > 0)
                {
                    chosen = tierMatches[Random.Range(0, tierMatches.Count)];
                }
            }

            if (chosen == null) return null;
            GameObject slot = new GameObject("Character Visual");
            slot.SetActive(false);
            slot.transform.SetParent(owner, false);

            GameObject visual = Instantiate(chosen, slot.transform, false);
            visual.name = chosen.name;
            visual.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            DisableImportedNpcBehaviours(visual);

            Animator animator = visual.GetComponentInChildren<Animator>(true);
            if (animator == null)
            {
                Destroy(slot);
                return null;
            }

            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            animator.enabled = true;

            NpcCharacterAnimation presenter = animator.GetComponent<NpcCharacterAnimation>();
            if (presenter == null)
            {
                presenter = animator.gameObject.AddComponent<NpcCharacterAnimation>();
            }

            slot.SetActive(true);
            return presenter;
        }

        private static void DisableImportedNpcBehaviours(GameObject root)
        {
            if (root == null) return;

            foreach (Behaviour b in root.GetComponentsInChildren<Behaviour>(true))
            {
                if (b == null) continue;
                string typeName = b.GetType().Name;
                if (b is NavMeshAgent ||
                    typeName == "PolyMorpher" ||
                    typeName.EndsWith("_WanderScript", StringComparison.Ordinal))
                {
                    b.enabled = false;
                }
            }

            Transform visualSlot = root.transform.Find("Character Visual");
            Transform colliderRoot = visualSlot != null ? visualSlot : root.transform;
            foreach (Collider col in colliderRoot.GetComponentsInChildren<Collider>(true))
            {
                if (col != null && col.gameObject != root)
                {
                    col.enabled = false;
                }
            }

            foreach (Rigidbody rb in root.GetComponentsInChildren<Rigidbody>(true))
            {
                if (rb != null)
                {
                    rb.isKinematic = true;
                }
            }
        }

        private void CreateOverheadBadge(Transform root, Color badgeColor)
        {
            Material badgeMat = CreateLitMaterial(badgeColor);
            CreateVisualPartWithRotation(
                "OverheadMarker",
                root,
                new Vector3(0f, 2.08f, 0f),
                Quaternion.Euler(45f, 45f, 0f),
                new Vector3(0.18f, 0.18f, 0.18f),
                badgeMat);
        }

        private void AttachClipboardProp(Transform root, NpcCharacterAnimation anim)
        {
            Material boardMat = CreateLitMaterial(new Color(0.28f, 0.19f, 0.12f, 1f));
            Material paperMat = CreateLitMaterial(new Color(0.95f, 0.96f, 0.98f, 1f));
            Material clipMat = CreateLitMaterial(new Color(0.68f, 0.72f, 0.76f, 1f));
            Material inkMat = CreateLitMaterial(new Color(0.22f, 0.26f, 0.34f, 1f));

            GameObject clipboard = new GameObject("ClipboardProp");
            Animator animator = anim != null
                ? anim.GetComponent<Animator>()
                : (root != null ? root.GetComponentInChildren<Animator>(true) : null);

            bool attachedToPalm = false;
            if (animator != null && animator.isHuman)
            {
                if (animator.isActiveAndEnabled)
                {
                    animator.Update(0f);
                }

                // 감사관은 WalkTexting/IdleTexting으로 점검하고 ThumbsUp/Warn으로 오른손 제스처를 하므로
                // 왼손 손바닥 기저(손가락 방향 = +Z, 손바닥 바깥 법선 = +Y)에 클립보드를 밀착 부착한다.
                if (TryAlignClipboardSocketToHand(animator, useLeftHand: true, clipboard.transform) ||
                    TryAlignClipboardSocketToHand(animator, useLeftHand: false, clipboard.transform))
                {
                    attachedToPalm = true;
                }
            }

            if (!attachedToPalm)
            {
                Transform fallbackHand = animator != null && animator.isHuman
                    ? (animator.GetBoneTransform(HumanBodyBones.LeftHand) ?? animator.GetBoneTransform(HumanBodyBones.RightHand))
                    : (anim != null ? anim.RightHand : null);

                if (fallbackHand != null)
                {
                    clipboard.transform.SetParent(fallbackHand, false);
                    clipboard.transform.localPosition = new Vector3(0f, 0.04f, 0.05f);
                    clipboard.transform.localRotation = Quaternion.identity;
                }
                else
                {
                    clipboard.transform.SetParent(root, false);
                    clipboard.transform.localPosition = new Vector3(-0.22f, 1.08f, 0.28f);
                    clipboard.transform.localRotation = Quaternion.Euler(55f, 12f, 0f);
                }
            }

            // 소켓 로컬 기준: +Z = 손가락 끝(클립보드 상단), +Y = 손바닥 정면(서류 면), +X = 손바닥 가로
            CreateVisualPart("Board", clipboard.transform, new Vector3(0f, 0.008f, 0.025f), new Vector3(0.185f, 0.012f, 0.245f), boardMat);
            CreateVisualPart("Paper", clipboard.transform, new Vector3(0f, 0.015f, 0.025f), new Vector3(0.155f, 0.004f, 0.205f), paperMat);
            CreateVisualPart("MetalClip", clipboard.transform, new Vector3(0f, 0.020f, 0.122f), new Vector3(0.072f, 0.012f, 0.022f), clipMat);
            CreateVisualPart("CheckLine1", clipboard.transform, new Vector3(0f, 0.018f, 0.068f), new Vector3(0.112f, 0.002f, 0.010f), inkMat);
            CreateVisualPart("CheckLine2", clipboard.transform, new Vector3(-0.010f, 0.018f, 0.025f), new Vector3(0.092f, 0.002f, 0.010f), inkMat);
            CreateVisualPart("CheckLine3", clipboard.transform, new Vector3(-0.005f, 0.018f, -0.018f), new Vector3(0.104f, 0.002f, 0.010f), inkMat);
        }

        private static bool TryAlignClipboardSocketToHand(Animator animator, bool useLeftHand, Transform socket)
        {
            Transform hand = animator.GetBoneTransform(useLeftHand ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
            Transform indexBase = animator.GetBoneTransform(useLeftHand ? HumanBodyBones.LeftIndexProximal : HumanBodyBones.RightIndexProximal);
            Transform middleBase = animator.GetBoneTransform(useLeftHand ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal);
            Transform littleBase = animator.GetBoneTransform(useLeftHand ? HumanBodyBones.LeftLittleProximal : HumanBodyBones.RightLittleProximal);

            if (hand == null || indexBase == null || middleBase == null || littleBase == null)
            {
                return false;
            }

            Vector3 fingersWorld = middleBase.position - hand.position;
            Vector3 acrossWorld = littleBase.position - indexBase.position;
            if (fingersWorld.sqrMagnitude < 0.00001f || acrossWorld.sqrMagnitude < 0.00001f)
            {
                return false;
            }

            fingersWorld.Normalize();
            // Unity 왼손 좌표계 기준:
            // - 오른손: Cross(fingers, little - index) = 손등(+back) → 손바닥 법선 = -Cross(...)
            // - 왼손:   Cross(fingers, little - index) = 손바닥(+palmOut)
            Vector3 cross = Vector3.Cross(fingersWorld, acrossWorld);
            if (cross.sqrMagnitude < 0.00001f)
            {
                return false;
            }

            Vector3 palmOut = (useLeftHand ? cross : -cross).normalized;
            Vector3 gripWorldPos = Vector3.Lerp(hand.position, middleBase.position, 0.72f)
                                   + palmOut * 0.016f
                                   + fingersWorld * 0.042f;
            Quaternion gripWorldRot = Quaternion.LookRotation(fingersWorld, palmOut);

            socket.SetPositionAndRotation(gripWorldPos, gripWorldRot);
            socket.SetParent(hand, true);
            return true;
        }

        private static Vector3[] ComputeNavPathCorners(Vector3 start, Vector3 end)
        {
            Vector3 s = SampleNavMeshOrFallback(start);
            Vector3 e = SampleNavMeshOrFallback(end);
            NavMeshPath path = new NavMeshPath();
            if (NavMesh.CalculatePath(s, e, NavMesh.AllAreas, path) &&
                path.corners != null &&
                path.corners.Length > 0)
            {
                if (path.corners.Length > 1)
                {
                    Vector3[] trimmed = new Vector3[path.corners.Length - 1];
                    Array.Copy(path.corners, 1, trimmed, 0, trimmed.Length);
                    return trimmed;
                }
                return path.corners;
            }
            return new[] { e };
        }

        private static bool AdvanceAlongCorners(
            Transform mover,
            Vector3[] corners,
            ref int cornerIndex,
            float speed,
            float dt)
        {
            if (mover == null || corners == null || corners.Length == 0 || cornerIndex >= corners.Length)
            {
                return true;
            }

            Vector3 target = corners[cornerIndex];
            Vector3 cur = mover.position;
            Vector3 delta = new Vector3(target.x - cur.x, 0f, target.z - cur.z);
            float dist = delta.magnitude;
            if (dist <= 0.14f)
            {
                cornerIndex++;
                return cornerIndex >= corners.Length;
            }

            Vector3 dir = delta / dist;
            float step = Mathf.Min(dist, speed * dt);
            mover.position = new Vector3(cur.x + dir.x * step, 0f, cur.z + dir.z * step);
            Quaternion targetRot = Quaternion.LookRotation(dir, Vector3.up);
            mover.rotation = Quaternion.RotateTowards(mover.rotation, targetRot, 540f * dt);
            return false;
        }

        private static void AlignDiningCustomerToStool(Transform npcRoot, float stoolTopY)
        {
            if (npcRoot == null) return;
            Animator anim = npcRoot.GetComponentInChildren<Animator>(true);
            if (anim == null || !anim.isHuman) return;

            Transform hips = anim.GetBoneTransform(HumanBodyBones.Hips);
            if (hips == null) return;

            float desiredHipsY = stoolTopY + 0.085f;
            float deltaY = desiredHipsY - hips.position.y;
            if (Mathf.Abs(deltaY) > 0.01f && Mathf.Abs(deltaY) < 0.45f)
            {
                Vector3 pos = npcRoot.position;
                pos.y = Mathf.Clamp(pos.y + deltaY, -0.08f, 0.35f);
                npcRoot.position = pos;
            }
        }

        private Vector3 ResolveShelfAislePosition(string shelfName, Vector3 fallback)
        {
            GameObject mapRoot = GameObject.Find("ConvenienceStore_Map");
            if (mapRoot != null)
            {
                Transform shelfTr = mapRoot.transform.Find(shelfName);
                if (shelfTr != null)
                {
                    Renderer rend = shelfTr.GetComponentInChildren<Renderer>();
                    if (rend != null)
                    {
                        Vector3 candidate = new Vector3(rend.bounds.center.x, 0f, rend.bounds.min.z - 0.65f);
                        return SampleNavMeshOrFallback(candidate);
                    }
                }
            }
            return SampleNavMeshOrFallback(fallback);
        }

        private Vector3 ResolveShelfCenterPosition(string shelfName, Vector3 fallback)
        {
            GameObject mapRoot = GameObject.Find("ConvenienceStore_Map");
            if (mapRoot != null)
            {
                Transform shelfTr = mapRoot.transform.Find(shelfName);
                if (shelfTr != null)
                {
                    Renderer rend = shelfTr.GetComponentInChildren<Renderer>();
                    if (rend != null)
                    {
                        return new Vector3(rend.bounds.center.x, 1.15f, rend.bounds.center.z);
                    }
                }
            }
            return new Vector3(fallback.x, 1.15f, fallback.z);
        }

        private Bounds ResolveStoreFloorBounds()
        {
            GameObject mapRoot = GameObject.Find("ConvenienceStore_Map");
            if (mapRoot != null)
            {
                Transform floorTr = mapRoot.transform.Find("Architecture/Floor");
                Renderer rend = floorTr != null ? floorTr.GetComponent<Renderer>() : null;
                if (rend != null) return rend.bounds;
            }
            return new Bounds(new Vector3(0f, 0f, 0f), new Vector3(16.8f, 0.2f, 10.6f));
        }

        private static Vector3 SampleNavMeshOrFallback(Vector3 desired)
        {
            desired.y = 0f;
            return NavMesh.SamplePosition(desired, out NavMeshHit hit, 3.0f, NavMesh.AllAreas)
                ? hit.position
                : desired;
        }

        private GameObject BuildDemoNpcVisual(
            string name,
            Vector3 position,
            Color bodyColor,
            Color headOrAccentColor,
            bool addWarningBeacon = false,
            bool addClipboard = false)
        {
            GameObject root = new GameObject(name);
            root.transform.SetParent(propsRoot, false);
            root.transform.position = position;

            Material bodyMat = CreateLitMaterial(bodyColor);
            Material accentMat = CreateLitMaterial(headOrAccentColor);

            GameObject body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            body.name = "Body";
            body.transform.SetParent(root.transform, false);
            body.transform.localPosition = new Vector3(0f, 0.90f, 0f);
            body.transform.localScale = new Vector3(0.55f, 0.85f, 0.55f);
            Collider bc = body.GetComponent<Collider>();
            if (bc != null) Destroy(bc);
            Renderer br = body.GetComponent<Renderer>();
            if (br != null) br.sharedMaterial = bodyMat;

            GameObject head = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            head.name = "Head";
            head.transform.SetParent(root.transform, false);
            head.transform.localPosition = new Vector3(0f, 1.62f, 0f);
            head.transform.localScale = new Vector3(0.36f, 0.36f, 0.36f);
            Collider hc = head.GetComponent<Collider>();
            if (hc != null) Destroy(hc);
            Renderer hr = head.GetComponent<Renderer>();
            if (hr != null) hr.sharedMaterial = accentMat;

            if (addWarningBeacon)
            {
                CreateVisualPartWithRotation("OverheadMarker", root.transform, new Vector3(0f, 2.08f, 0f), Quaternion.Euler(45f, 45f, 0f), new Vector3(0.18f, 0.18f, 0.18f), accentMat);
            }

            if (addClipboard)
            {
                CreateVisualPart("ClipboardProp", root.transform, new Vector3(0.24f, 1.12f, 0.32f), new Vector3(0.24f, 0.32f, 0.04f), accentMat);
            }

            return root;
        }

        private static GameObject CreateVisualPart(string name, Transform parent, Vector3 localPos, Vector3 localScale, Material mat)
        {
            return CreateVisualPartWithRotation(name, parent, localPos, Quaternion.identity, localScale, mat);
        }

        private static GameObject CreateVisualPartWithRotation(
            string name,
            Transform parent,
            Vector3 localPos,
            Quaternion localRot,
            Vector3 localScale,
            Material mat)
        {
            GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = name;
            cube.transform.SetParent(parent, false);
            cube.transform.localPosition = localPos;
            cube.transform.localRotation = localRot;
            cube.transform.localScale = localScale;
            Collider col = cube.GetComponent<Collider>();
            if (col != null) Destroy(col);
            Renderer rend = cube.GetComponent<Renderer>();
            if (rend != null && mat != null)
            {
                rend.sharedMaterial = mat;
            }
            return cube;
        }

        private static void AttachInteractCollider(
            GameObject target,
            DailyEventInteractKind kind,
            int subId,
            Vector3 size,
            Vector3 center)
        {
            BoxCollider col = target.GetComponent<BoxCollider>();
            if (col == null) col = target.AddComponent<BoxCollider>();
            col.enabled = true;
            col.isTrigger = true;
            col.size = size;
            col.center = center;

            DailyEventInteractableMarker marker = target.GetComponent<DailyEventInteractableMarker>();
            if (marker == null) marker = target.AddComponent<DailyEventInteractableMarker>();
            marker.enabled = true;
            marker.Kind = kind;
            marker.SubId = subId;
        }

        private Material CreateLitMaterial(Color color)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Material mat = new Material(shader) { color = color };
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            createdMaterials.Add(mat);
            return mat;
        }

        private Material CreateTransparentWaterMaterial(Color color)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit")
                            ?? Shader.Find("Universal Render Pipeline/Lit")
                            ?? Shader.Find("Standard");
            Material mat = new Material(shader);
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 0f);
            if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
            if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            mat.color = color;
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = 3000;
            createdMaterials.Add(mat);
            return mat;
        }
    }
}
