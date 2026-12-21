using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using OpenSourceTeam6.Customers.Unity;
using OpenSourceTeam6.UI.Core;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace OpenSourceTeam6.UI.Unity
{
    using Camera = UnityEngine.Camera;
    using Time = UnityEngine.Time;

    /// <summary>
    /// 편의점 54종 물품의 단가·현재 재고·판매 개수·총 매출을 관리하며,
    /// 손님 NPC(NpcPopulationController)의 매대 픽업(재고 -1) → 계산대 대기 →
    /// 플레이어 포스기 직접 상호작용([E] 키) 또는 알바 계산대 배치(StaffWorkRole.Checkout + Arrived) 시
    /// 결제 확정·매출 반영·판매 로그 파일 저장·손님 퇴장을 연동한다.
    /// </summary>
    public sealed class StoreInventoryManager : MonoBehaviour
    {
        public const string DefaultSalesLogFileName = "store_sales_log.txt";
        private const float SharedCheckoutX = -6.20f;
        private const float SharedCheckoutZ = -1.55f;
        private const float SharedCheckoutItemSpotZ = -2.06f;
        private const float SharedCounterTopY = 1.04f;
        private static readonly Vector3[] ShelfApproachDirections =
            { Vector3.right, Vector3.left, Vector3.forward, Vector3.back };
        private static readonly float[] ShelfStandDistances = { 0.42f, 0.56f, 0.68f };

        [Serializable]
        public struct StockSeedEntry
        {
            public string itemId;
            public int initialStock;
        }

        /// <summary>
        /// 추후 매장 평가 시스템 연동을 위한 손님 빈손 이탈 기록 (일반 품절 vs 진상 매대 난장판 구분).
        /// </summary>
        public readonly struct CustomerWalkoutRecord
        {
            public int CustomerId { get; }
            public StoreItemCategory Category { get; }
            public bool IsMessyShelf { get; }
            public int PenaltyWon { get; }

            public CustomerWalkoutRecord(int customerId, StoreItemCategory category, bool isMessyShelf, int penaltyWon)
            {
                CustomerId = customerId;
                Category = category;
                IsMessyShelf = isMessyShelf;
                PenaltyWon = penaltyWon;
            }
        }

        [Header("연동 대상")]
        [SerializeField] private StoreUiSessionController uiController;
        [SerializeField] private NpcPopulationController npcPopulation;

        [Header("포스기 상호작용 · 알바 자동 계산 설정")]
        [SerializeField] private float playerPosInteractDistance = 2.0f;
        [SerializeField] private float staffAutoCheckoutSeconds = 1.4f;

        [Header("품절 · 매대 난장판 · 계산 대기 손님 이탈 평가 감점")]
        [SerializeField, Min(1f)] private float outOfStockWalkoutReputationPenalty = 4f;
        [SerializeField, Min(1f)] private float messyShelfWalkoutReputationPenalty = 10f;
        [SerializeField, Min(1f)] private float checkoutTimeoutReputationPenalty = 10f;
        [SerializeField] private int todayOutOfStockWalkoutCount;
        [SerializeField] private int todayMessyShelfWalkoutCount;
        [SerializeField] private int todayCheckoutTimeoutWalkoutCount;

        [Header("초기 진열 재고 (맵 배치 개수 자동 기록)")]
        [SerializeField] private List<StockSeedEntry> initialStockSeeds = new List<StockSeedEntry>();

        [Header("실시간 재고 · 매출 현황 (읽기 확인용)")]
        [SerializeField] private int todayUnitsSold;
        [SerializeField] private int todayRevenueWon;
        [SerializeField] private int cumulativeRevenueWon;
        [SerializeField] private int totalRemainingStock;
        [SerializeField] private int waitingCheckoutCustomerId = -1;
        [SerializeField] private string waitingCheckoutProductTag = string.Empty;
        [SerializeField] private List<StoreItemRecord> liveItemsSnapshot = new List<StoreItemRecord>();

        private StoreInventoryLedger ledger;
        internal sealed class DayStartCheckpoint
        {
            internal readonly StoreInventoryLedger Ledger;
            internal readonly Dictionary<GameObject, bool> ShelfStates;
            internal readonly int SaleRandomSeed;

            internal DayStartCheckpoint(StoreInventoryLedger ledger, Dictionary<GameObject, bool> shelfStates, int saleRandomSeed)
            {
                Ledger = ledger;
                ShelfStates = shelfStates;
                SaleRandomSeed = saleRandomSeed;
            }
        }

        private readonly Dictionary<int, string> pendingCustomerPickedItemIds = new Dictionary<int, string>();
        private readonly Dictionary<int, GameObject> customerHiddenShelfVisuals = new Dictionary<int, GameObject>();
        private readonly Dictionary<string, List<GameObject>> shelfVisualsByItemId = new Dictionary<string, List<GameObject>>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<StoreItemCategory, List<GameObject>> shelfVisualsByCategory = new Dictionary<StoreItemCategory, List<GameObject>>();
        private readonly Dictionary<StoreItemCategory, Transform> runtimeShelfPickupPoints = new Dictionary<StoreItemCategory, Transform>();
        private readonly Dictionary<StoreItemCategory, Transform> runtimeShelfLookTargets = new Dictionary<StoreItemCategory, Transform>();
        private bool isShelfVisualsIndexed;
        private bool isNpcProductsConfigured;
        private int saleRandomSeed = 101;
        private bool isNpcSubscribed;
        private float staffCheckoutTimer;
        private int lastWaitingCustomerId = -1;
        private Camera playerCamera;
        private Transform cashRegisterTransform;
        private Transform counterMonitorTransform;
        private Transform manualCubeTransform;
        private NpcEmployeeAnimation employeeAnimation;
        private Transform employeeRegisterTapTarget;
        private GameObject carriedTemplatesRoot;
        private readonly Dictionary<StoreItemCategory, GameObject> carriedTemplateByCategory = new Dictionary<StoreItemCategory, GameObject>();
        private bool isCheckoutLaneConfigured;
        private GameObject posPromptBadgeObj;
        private Text posPromptBadgeText;
        private int displayedTodayRevenueWon;
        private int displayedTodayUnitsSold;
        private Coroutine checkoutSoundAndRollCoroutine;
        private bool isCheckoutSoundInProgress;
        private StoreCleanlinessEventController cleanlinessController;
        private StoreDailyEventsController dailyEventsController;
        private StoreCustomerQuestionController customerQuestionController;

        public StoreInventoryLedger Ledger
        {
            get
            {
                EnsureInitialized();
                return ledger;
            }
        }

        public int TodayRevenueWon => Ledger.TodayRevenueWon;
        public int DisplayedTodayRevenueWon
        {
            get
            {
                EnsureInitialized();
                return displayedTodayRevenueWon;
            }
        }
        public int CumulativeRevenueWon => Ledger.CumulativeRevenueWon;
        public int TodayUnitsSold => Ledger.TodayUnitsSold;
        public int DisplayedTodayUnitsSold
        {
            get
            {
                EnsureInitialized();
                return displayedTodayUnitsSold;
            }
        }
        public int TotalRemainingStock => Ledger.TotalCurrentStock;
        public int TodayOutOfStockWalkoutCount => todayOutOfStockWalkoutCount;
        public int TodayMessyShelfWalkoutCount => todayMessyShelfWalkoutCount;
        public int TodayCheckoutTimeoutWalkoutCount => todayCheckoutTimeoutWalkoutCount;
        public StoreCustomerQuestionController CustomerQuestionController => EnsureCustomerQuestionController();
        public string SalesLogFilePath => Path.Combine(Application.persistentDataPath, DefaultSalesLogFileName);

        public event Action<StoreItemRecord, int> ItemSold;
        public event Action<int, string> CustomerItemReserved;
        public event Action<int, string> CustomerSaleCommitted;
        public event Action<CustomerWalkoutRecord> CustomerWalkoutRecorded;

        private void Awake()
        {
            EnsureInitialized();
        }

        private void OnEnable()
        {
            BindNpcPopulationEvents();
        }

        private void Start()
        {
            if (uiController == null)
            {
                uiController = FindAnyObjectByType<StoreUiSessionController>();
            }

            if (npcPopulation == null)
            {
                npcPopulation = FindAnyObjectByType<NpcPopulationController>();
            }

            BindNpcPopulationEvents();
            ResolveCounterObjects();
            IndexSceneShelfVisuals(syncLedgerCounts: true);
            EnsureNpcShelfProductsConfigured();
            EnsureCleanlinessController();
            EnsureDailyEventsController();
            EnsureCustomerQuestionController();
            SyncInspectorMirror();
            SaveSalesLogToDisk();
        }

        private void OnDisable()
        {
            if (checkoutSoundAndRollCoroutine != null)
            {
                StopCoroutine(checkoutSoundAndRollCoroutine);
                checkoutSoundAndRollCoroutine = null;
            }
            isCheckoutSoundInProgress = false;
            UnbindNpcPopulationEvents();
            SetPosPromptVisible(false, string.Empty);
        }

        private void Update()
        {
            if (uiController == null)
            {
                uiController = FindAnyObjectByType<StoreUiSessionController>();
                if (uiController == null) return;
            }

            if (npcPopulation == null)
            {
                npcPopulation = FindAnyObjectByType<NpcPopulationController>();
                if (npcPopulation != null)
                {
                    BindNpcPopulationEvents();
                    EnsureNpcShelfProductsConfigured();
                }
            }

            bool isPlayableInGame = uiController.CurrentMode == UiScreenMode.InGame &&
                                    !uiController.IsPauseMenuOpen &&
                                    !uiController.IsSettingsOpen &&
                                    !uiController.IsTransitionFading &&
                                    !StoreStartupLoadingWarmup.IsWarmingUp;

            if (npcPopulation != null)
            {
                if (!npcPopulation.WaitForExternalCheckout)
                {
                    npcPopulation.WaitForExternalCheckout = true;
                }

                if (npcPopulation.IsPaused != !isPlayableInGame)
                {
                    npcPopulation.SetPaused(!isPlayableInGame);
                }

                cleanlinessController?.Initialize(this, uiController, npcPopulation);
                dailyEventsController?.Initialize(this, uiController, npcPopulation, cleanlinessController);
                EnsureCustomerQuestionController();
                customerQuestionController?.Initialize(this, uiController, npcPopulation, null);
            }

            if (!isPlayableInGame)
            {
                dailyEventsController?.SetPlayerHoldingDrain(false);
                dailyEventsController?.SetPlayerHoldingMessyShelf(-1, false);
                SetPosPromptVisible(false, string.Empty);
                return;
            }

            UpdateCheckoutLoop(Time.deltaTime);
        }

        private void BindNpcPopulationEvents()
        {
            if (npcPopulation == null || isNpcSubscribed) return;

            npcPopulation.WaitForExternalCheckout = true;
            npcPopulation.CanTakeFromShelf = CanCustomerTakeTagFromShelf;
            npcPopulation.ProductPickedUp -= HandleCustomerProductPickedUp;
            npcPopulation.ProductPickedUp += HandleCustomerProductPickedUp;
            npcPopulation.CustomerLeftWithoutStock -= HandleCustomerLeftWithoutStock;
            npcPopulation.CustomerLeftWithoutStock += HandleCustomerLeftWithoutStock;
            npcPopulation.CustomerCheckoutTimedOut -= HandleCustomerCheckoutTimedOut;
            npcPopulation.CustomerCheckoutTimedOut += HandleCustomerCheckoutTimedOut;
            npcPopulation.CustomerRemoved -= HandleCustomerRemoved;
            npcPopulation.CustomerRemoved += HandleCustomerRemoved;
            isNpcSubscribed = true;
        }

        private void UnbindNpcPopulationEvents()
        {
            if (npcPopulation == null || !isNpcSubscribed) return;

            if (npcPopulation.CanTakeFromShelf == CanCustomerTakeTagFromShelf)
            {
                npcPopulation.CanTakeFromShelf = null;
            }
            npcPopulation.ProductPickedUp -= HandleCustomerProductPickedUp;
            npcPopulation.CustomerLeftWithoutStock -= HandleCustomerLeftWithoutStock;
            npcPopulation.CustomerCheckoutTimedOut -= HandleCustomerCheckoutTimedOut;
            npcPopulation.CustomerRemoved -= HandleCustomerRemoved;
            isNpcSubscribed = false;
        }

        private bool CanCustomerTakeTagFromShelf(string productTag)
        {
            EnsureInitialized();
            return ledger.HasStockForTag(productTag);
        }

        private void HandleCustomerLeftWithoutStock(int customerId, string productTag)
        {
            EnsureInitialized();
            if (!StoreInventoryCatalog.TryParseCategoryTag(productTag, out StoreItemCategory category))
            {
                return;
            }

            RecordCustomerWalkoutWithoutStock(customerId, category);
        }

        private void HandleCustomerCheckoutTimedOut(int customerId, string productTag, float waitedSeconds)
        {
            EnsureInitialized();

            ReturnCustomerReservation(customerId);

            if (waitingCheckoutCustomerId == customerId)
            {
                waitingCheckoutCustomerId = -1;
                waitingCheckoutProductTag = string.Empty;
                lastWaitingCustomerId = -1;
                staffCheckoutTimer = 0f;
            }

            SyncInspectorMirror();

            todayCheckoutTimeoutWalkoutCount++;
            float auditorScale = dailyEventsController != null
                ? DailyEventRules.GetPenaltyMultiplier(dailyEventsController.IsAuditorActive)
                : 1f;
            float repPenalty = Mathf.Max(1f, Mathf.Round(checkoutTimeoutReputationPenalty * auditorScale));
            uiController?.NotifyEventReputationPenalty("계산 대기 이탈", repPenalty);

            uiController?.AudioPlayer?.PlaySfx(StoreSfxId.ReactionComplain);
            uiController?.PushCommandFeedback(
                new VoiceCommandFeedback(
                    CommandFeedbackKind.SystemOrMoveError,
                    string.Empty,
                    "CHECKOUT_TIMEOUT_WALKOUT",
                    $"[계산 대기 이탈] 손님#{customerId}이(가) {waitedSeconds:0.#}초간 계산을 기다리다 그냥 나갔습니다! (매장 평가 하락)"),
                playFeedbackSfx: false);
        }

        /// <summary>
        /// 재고가 0(일반 품절 또는 진상 매대 난장판)이라 손님이 물건을 못 사고 빈손으로 퇴장할 때 호출.
        /// 진상 매대 난장판인 경우 일반 품절보다 더 큰 매출 패널티를 적용하고 평가용 카운터/이벤트를 기록한다.
        /// </summary>
        public int RecordCustomerWalkoutWithoutStock(int customerId, StoreItemCategory category)
        {
            EnsureInitialized();
            bool isMessy = ledger.IsCategorySuspendedByMess(category) ||
                           (dailyEventsController != null && dailyEventsController.IsCategoryMessy(category));
            string catLabel = StoreInventoryCatalog.GetCategoryLabelKorean(category);

            int penaltyWon = 0;
            if (isMessy)
            {
                todayMessyShelfWalkoutCount++;
                float auditorScale = dailyEventsController != null
                    ? DailyEventRules.GetPenaltyMultiplier(dailyEventsController.IsAuditorActive)
                    : 1f;
                float repPenalty = Mathf.Max(1f, Mathf.Round(messyShelfWalkoutReputationPenalty * auditorScale));
                uiController?.NotifyEventReputationPenalty("매대 난장판 이탈", repPenalty);

                CustomerWalkoutRecorded?.Invoke(new CustomerWalkoutRecord(customerId, category, isMessyShelf: true, penaltyWon: 0));
                uiController?.AudioPlayer?.PlaySfx(StoreSfxId.ReactionComplain);
                uiController?.PushCommandFeedback(
                    new VoiceCommandFeedback(
                        CommandFeedbackKind.SystemOrMoveError,
                        string.Empty,
                        "MESSY_SHELF_WALKOUT",
                        $"[매대 난장판 이탈] 어질러진 {catLabel} 매대를 보고 손님이 그냥 나갔습니다! (매장 평가 하락)"),
                    playFeedbackSfx: false);
            }
            else
            {
                todayOutOfStockWalkoutCount++;
                float repPenalty = Mathf.Max(1f, Mathf.Round(outOfStockWalkoutReputationPenalty));
                uiController?.NotifyEventReputationPenalty("품절 이탈", repPenalty);

                CustomerWalkoutRecorded?.Invoke(new CustomerWalkoutRecord(customerId, category, isMessyShelf: false, penaltyWon: 0));
                uiController?.AudioPlayer?.PlaySfx(StoreSfxId.ReactionComplain);
                uiController?.PushCommandFeedback(
                    new VoiceCommandFeedback(
                        CommandFeedbackKind.SystemOrMoveError,
                        string.Empty,
                        "OUT_OF_STOCK_WALKOUT",
                        $"[품절 이탈] {catLabel} 매대 재고가 0개라 손님이 빈손으로 나갔습니다. (매장 평가 하락)"),
                    playFeedbackSfx: false);
            }

            return penaltyWon;
        }

        private void HandleCustomerProductPickedUp(int customerId, string productTag)
        {
            EnsureInitialized();
            if (!isShelfVisualsIndexed)
            {
                IndexSceneShelfVisuals(syncLedgerCounts: false);
            }

            saleRandomSeed = unchecked(saleRandomSeed * 1103515245 + 12345 + customerId * 31);

            bool returnedReservation = ReturnCustomerReservation(customerId);

            if (ledger.TryPickupFromShelfByTag(productTag, saleRandomSeed, out StoreItemRecord picked))
            {
                pendingCustomerPickedItemIds[customerId] = picked.ItemId;
                GameObject hiddenVisual = HideOneShelfVisual(picked.ItemId, picked.Category);
                if (hiddenVisual != null)
                {
                    customerHiddenShelfVisuals[customerId] = hiddenVisual;
                }
                SyncInspectorMirror();
                CustomerItemReserved?.Invoke(customerId, picked.ProductTag);
                uiController?.AudioPlayer?.PlaySfx(StoreSfxId.ItemPickupOrPlace);
            }
            else if (returnedReservation)
            {
                SyncInspectorMirror();
            }
        }

        private void HandleCustomerRemoved(int customerId)
        {
            if (ReturnCustomerReservation(customerId))
                SyncInspectorMirror();
        }

        private bool ReturnCustomerReservation(int customerId)
        {
            bool returned = pendingCustomerPickedItemIds.Remove(customerId, out string itemId) &&
                            ledger.ReturnPickedItemToShelf(itemId);
            if (customerHiddenShelfVisuals.Remove(customerId, out GameObject hiddenVisual) && hiddenVisual != null)
                hiddenVisual.SetActive(true);
            return returned;
        }

        private void UpdateCheckoutLoop(float deltaTime)
        {
            if (npcPopulation == null)
            {
                SetPosPromptVisible(false, string.Empty);
                return;
            }

            bool hasWaitingCustomer = npcPopulation.TryGetCurrentCheckout(out int customerId, out string productTag);
            waitingCheckoutCustomerId = hasWaitingCustomer ? customerId : -1;
            waitingCheckoutProductTag = hasWaitingCustomer ? (productTag ?? string.Empty) : string.Empty;

            if (!hasWaitingCustomer)
            {
                lastWaitingCustomerId = -1;
                staffCheckoutTimer = 0f;
            }
            else if (customerId != lastWaitingCustomerId)
            {
                lastWaitingCustomerId = customerId;
                staffCheckoutTimer = 0f;
            }

            // 1. 공용 계산대 동선 고정 및 알바생(StaffWorkRole.Checkout) 도착 시 자동 결제 처리
            bool isStaffStationedAtCheckout =
                uiController.CurrentEmployeeRole == StaffWorkRole.Checkout &&
                uiController.CurrentEmployeeMoveBadge == StaffMoveBadge.Arrived;

            ResolveCounterObjects();
            EnsureSharedCheckoutCounterLane();

            if (isStaffStationedAtCheckout)
            {
                OrientStaffTowardCounter(deltaTime);
            }

            if (hasWaitingCustomer && isStaffStationedAtCheckout && !isCheckoutSoundInProgress)
            {
                float efficiency = StressRules.GetEfficiencyMultiplier(uiController.CurrentEmployeeStress);
                staffCheckoutTimer += deltaTime * Mathf.Max(0.35f, efficiency);
                if (staffCheckoutTimer >= Mathf.Max(0.4f, staffAutoCheckoutSeconds))
                {
                    staffCheckoutTimer = 0f;
                    TryProcessWaitingCheckout(isPlayerAction: false);
                    hasWaitingCustomer = npcPopulation.TryGetCurrentCheckout(out customerId, out productTag);
                }
            }

            // 2. 플레이어가 공용 포스기/일차 이벤트 오브젝트를 바라볼 때 안내 · [E] 직접 상호작용
            if (uiController.IsCommandOverlayOpen || uiController.IsExternalModalOpen)
            {
                cleanlinessController?.StopPlayerCleaningHold();
                dailyEventsController?.SetPlayerHoldingDrain(false);
                dailyEventsController?.SetPlayerHoldingMessyShelf(-1, false);
                SetPosPromptVisible(false, string.Empty);
                return;
            }

            // 카운터 위 긴급 전화기·담배·도둑·배수구·어질러진 매대 등 일차별 이벤트 상호작용이 직접 조준된 경우 우선 처리
            if (dailyEventsController != null &&
                dailyEventsController.TryGetLookedAtEventPrompt(
                    playerCamera,
                    out string eventPrompt,
                    out DailyEventInteractKind eventKind,
                    out int eventSubId))
            {
                cleanlinessController?.StopPlayerCleaningHold();
                Keyboard kb = Keyboard.current;
                if (eventKind == DailyEventInteractKind.FloorDrain)
                {
                    dailyEventsController.SetPlayerHoldingMessyShelf(-1, false);
                    bool holdingDrain = kb != null && kb.eKey.isPressed;
                    dailyEventsController.SetPlayerHoldingDrain(holdingDrain);
                    if (dailyEventsController.TryGetLookedAtEventPrompt(playerCamera, out string liveDrainPrompt, out _, out _))
                    {
                        eventPrompt = liveDrainPrompt;
                    }
                    SetPosPromptVisible(true, eventPrompt);
                }
                else if (eventKind == DailyEventInteractKind.MessyShelf)
                {
                    dailyEventsController.SetPlayerHoldingDrain(false);
                    bool holdingMessy = kb != null && kb.eKey.isPressed;
                    dailyEventsController.SetPlayerHoldingMessyShelf(eventSubId, holdingMessy);
                    if (dailyEventsController.TryGetLookedAtEventPrompt(playerCamera, out string liveMessyPrompt, out _, out _))
                    {
                        eventPrompt = liveMessyPrompt;
                    }
                    SetPosPromptVisible(true, eventPrompt);
                }
                else
                {
                    dailyEventsController.SetPlayerHoldingDrain(false);
                    dailyEventsController.SetPlayerHoldingMessyShelf(-1, false);
                    SetPosPromptVisible(true, eventPrompt);
                    if (kb != null && kb.eKey.wasPressedThisFrame)
                    {
                        dailyEventsController.InteractByPlayer(eventKind, eventSubId);
                    }
                }
                return;
            }

            dailyEventsController?.SetPlayerHoldingDrain(false);
            dailyEventsController?.SetPlayerHoldingMessyShelf(-1, false);

            // 입장 후 상품 위치를 물어보는 손님을 바라볼 때 [E] 키로 몇 번 매대인지 안내 선택지 모달 열기
            if (customerQuestionController != null &&
                customerQuestionController.TryGetLookedAtQuestionPrompt(
                    playerCamera,
                    out string questionPrompt,
                    out int questionCustomerId))
            {
                cleanlinessController?.StopPlayerCleaningHold();
                SetPosPromptVisible(true, questionPrompt);
                Keyboard kb = Keyboard.current;
                if (kb != null && kb.eKey.wasPressedThisFrame)
                {
                    customerQuestionController.OpenQuestionChoiceModal(questionCustomerId);
                }
                return;
            }

            bool lookingAtSharedPos = IsPlayerLookingAtCounter(cashRegisterTransform, counterMonitorTransform, hasWaitingCustomer);
            if (lookingAtSharedPos)
            {
                cleanlinessController?.StopPlayerCleaningHold();
                if (isCheckoutSoundInProgress)
                {
                    SetPosPromptVisible(true, "[공용 계산대]  계산 처리 중...");
                    return;
                }

                if (hasWaitingCustomer)
                {
                    StoreItemRecord previewItem = PeekWaitingCustomerItem(customerId, productTag);
                    string itemLabel = previewItem != null
                        ? $"{previewItem.DisplayName} (+{previewItem.UnitPriceWon:N0}원)"
                        : $"{productTag}";
                    string prompt = isStaffStationedAtCheckout
                        ? $"[E]  공용 포스기 직접 결제 (알바 응대 중)  ·  {itemLabel}"
                        : $"[E]  공용 포스기 결제하기  ·  {itemLabel}";
                    SetPosPromptVisible(true, prompt);

                    Keyboard kb = Keyboard.current;
                    if (kb != null && kb.eKey.wasPressedThisFrame)
                    {
                        TryProcessWaitingCheckout(isPlayerAction: true);
                    }
                }
                else if (dailyEventsController != null &&
                         dailyEventsController.TryGetWaitingDiningCheckout(out int diningId, out string diningItem, out int diningPrice))
                {
                    string prompt = isStaffStationedAtCheckout
                        ? $"[E]  공용 포스기 결제 (취식 손님 · 알바 응대 중)  ·  {diningItem} (+{diningPrice:N0}원)"
                        : $"[E]  공용 포스기 결제하기 (취식 손님)  ·  {diningItem} (+{diningPrice:N0}원)";
                    SetPosPromptVisible(true, prompt);

                    Keyboard kb = Keyboard.current;
                    if (kb != null && kb.eKey.wasPressedThisFrame)
                    {
                        dailyEventsController.TryCheckoutDiningCustomerById(diningId, byEmployee: false);
                    }
                }
                else
                {
                    string waitMsg;
                    if (isStaffStationedAtCheckout)
                    {
                        waitMsg = "[공용 계산대]  알바가 계산대를 보고 있습니다 (자동 결제)";
                    }
                    else
                    {
                        waitMsg = npcPopulation != null && npcPopulation.ActiveCustomers > 0
                            ? "[공용 계산대]  손님이 물건을 고르거나 이동 중입니다"
                            : "[공용 계산대]  현재 계산 대기 중인 손님이 없습니다";
                    }
                    SetPosPromptVisible(true, waitMsg);
                }
                return;
            }

            if (cleanlinessController != null &&
                cleanlinessController.TryGetLookedAtSpillPrompt(playerCamera, out string cleanPrompt, out int lookedSpillId))
            {
                Keyboard kb = Keyboard.current;
                bool holdingCleanKey = kb != null && kb.eKey.isPressed;
                if (holdingCleanKey)
                {
                    cleanlinessController.TickPlayerCleaningHold(lookedSpillId, playerCamera, Time.deltaTime);
                    if (cleanlinessController.TryGetLookedAtSpillPrompt(playerCamera, out string updatedPrompt, out _))
                    {
                        SetPosPromptVisible(true, updatedPrompt);
                    }
                    else
                    {
                        SetPosPromptVisible(false, string.Empty);
                    }
                }
                else
                {
                    cleanlinessController.StopPlayerCleaningHold();
                    SetPosPromptVisible(true, cleanPrompt);
                }
                return;
            }

            cleanlinessController?.StopPlayerCleaningHold();
            SetPosPromptVisible(false, string.Empty);
        }

        private StoreItemRecord PeekWaitingCustomerItem(int customerId, string productTag)
        {
            EnsureInitialized();
            if (pendingCustomerPickedItemIds.TryGetValue(customerId, out string reservedItemId) &&
                ledger.TryGetItem(reservedItemId, out StoreItemRecord rec))
            {
                return rec;
            }

            if (StoreInventoryCatalog.TryParseCategoryTag(productTag, out StoreItemCategory cat))
            {
                IReadOnlyList<StoreItemRecord> all = ledger.Items;
                for (int i = 0; i < all.Count; i++)
                {
                    if (all[i].Category == cat) return all[i];
                }
            }

            return null;
        }

        public bool TryProcessWaitingCheckout(bool isPlayerAction)
        {
            EnsureInitialized();
            if (npcPopulation == null || npcPopulation.IsPaused || isCheckoutSoundInProgress) return false;
            if (!npcPopulation.TryGetCurrentCheckout(out int customerId, out string productTag) || customerId < 0)
            {
                return false;
            }

            bool reservedByCustomer = pendingCustomerPickedItemIds.TryGetValue(customerId, out string targetItemId);
            if (!reservedByCustomer)
            {
                saleRandomSeed = unchecked(saleRandomSeed * 1103515245 + 12345 + customerId);
                if (!ledger.TryPickupFromShelfByTag(productTag, saleRandomSeed, out StoreItemRecord fallbackPicked))
                {
                    return false;
                }
                targetItemId = fallbackPicked.ItemId;
            }

            if (string.IsNullOrEmpty(targetItemId))
            {
                return false;
            }

            int dayNum = uiController != null ? Mathf.Max(1, uiController.CurrentDayNumber) : 1;
            string clockText = uiController != null
                ? StoreDayTimeRules.FormatGameClockStepped(uiController.CurrentGameHour, 10)
                : "08:00";
            string actorCode = isPlayerAction ? "PLAYER" : "STAFF";

            int startDisplayedRevenueWon = displayedTodayRevenueWon;

            if (!ledger.CommitPickedItemCheckout(
                    targetItemId,
                    dayNum,
                    customerId,
                    actorCode,
                    clockText,
                    out StoreItemRecord soldItem,
                    out int revenueWon))
            {
                if (!reservedByCustomer)
                    ledger.ReturnPickedItemToShelf(targetItemId);
                return false;
            }

            pendingCustomerPickedItemIds.Remove(customerId);
            customerHiddenShelfVisuals.Remove(customerId);
            if (!reservedByCustomer)
                HideOneShelfVisual(soldItem.ItemId, soldItem.Category);

            SyncInspectorMirror();
            CustomerSaleCommitted?.Invoke(customerId, soldItem.ProductTag);
            SaveSalesLogToDisk();

            ItemSold?.Invoke(soldItem, revenueWon);

            string actorLabel = isPlayerAction ? "점장 직접 계산[E]" : "알바 계산 완료";
            uiController?.PushCommandFeedback(
                new VoiceCommandFeedback(
                    CommandFeedbackKind.Accepted,
                    string.Empty,
                    $"POS_CHECKOUT (+{revenueWon:N0}원)",
                    $"[{actorLabel}] 손님#{customerId} · [{soldItem.ProductTag}] {soldItem.DisplayName} +{revenueWon:N0}원 결제 완료! (당일 매출 {ledger.TodayRevenueWon:N0}원)"),
                playFeedbackSfx: false);

            if (!isPlayerAction)
            {
                TriggerStaffCheckoutAnimation();
            }

            // 결제 사운드 재생 중 계산 대기 타임아웃으로 이탈하지 않도록 처리 중 상태로 잠금
            npcPopulation.MarkCheckoutProcessing(customerId);

            // 삑 - 타자 - 코인 소리가 모두 끝난 뒤 손님이 계산대 위 물건을 다시 손에 들고 퇴장하도록 지연 완료
            TriggerCheckoutAudioAndRevenueRoll(
                startDisplayedRevenueWon,
                ledger.TodayRevenueWon,
                ledger.TodayUnitsSold,
                pendingCompleteCustomerId: customerId,
                notifyStaffTaskDone: !isPlayerAction);

            return true;
        }

        private void TriggerCheckoutAudioAndRevenueRoll(
            int startRevenueWon,
            int targetRevenueWon,
            int targetUnitsSold,
            int pendingCompleteCustomerId = -1,
            bool notifyStaffTaskDone = false)
        {
            // 1단계: 바코드 스캔 '삑!' 효과음 즉시 재생
            uiController?.AudioPlayer?.PlaySfx(StoreSfxId.BarcodeCheckout);

            if (!isActiveAndEnabled)
            {
                isCheckoutSoundInProgress = false;
                displayedTodayRevenueWon = targetRevenueWon;
                displayedTodayUnitsSold = targetUnitsSold;
                uiController?.NotifyInventoryRevenueChanged();
                if (pendingCompleteCustomerId >= 0)
                {
                    npcPopulation?.TryCompleteCurrentCheckout(pendingCompleteCustomerId);
                }
                if (notifyStaffTaskDone)
                {
                    uiController?.NotifyEmployeeTaskCompleted(StaffWorkRole.Checkout);
                }
                return;
            }

            if (checkoutSoundAndRollCoroutine != null)
            {
                StopCoroutine(checkoutSoundAndRollCoroutine);
                checkoutSoundAndRollCoroutine = null;
            }

            isCheckoutSoundInProgress = pendingCompleteCustomerId >= 0;
            checkoutSoundAndRollCoroutine = StartCoroutine(
                RunCheckoutSoundAndRevenueRollCoroutine(
                    startRevenueWon,
                    targetRevenueWon,
                    targetUnitsSold,
                    pendingCompleteCustomerId,
                    notifyStaffTaskDone));
        }

        private IEnumerator RunCheckoutSoundAndRevenueRollCoroutine(
            int startRevenueWon,
            int targetRevenueWon,
            int targetUnitsSold,
            int pendingCompleteCustomerId,
            bool notifyStaffTaskDone)
        {
            // 1단계('삑!' 소리) 직후 대기 -> 2단계('타자/클릭' 소리) 재생
            yield return WaitUnpausedUnscaled(0.28f);
            uiController?.AudioPlayer?.PlaySfx(StoreSfxId.CheckoutClick);

            // 2단계('타자/클릭' 소리) 직후 대기 -> 3단계('코인' 소리) 재생 + 매출 숫자 카운팅 시작
            yield return WaitUnpausedUnscaled(0.22f);
            uiController?.AudioPlayer?.PlaySfx(StoreSfxId.CheckoutCoin);
            displayedTodayUnitsSold = targetUnitsSold;

            // 코인 소리가 울리는 동안(약 0.68초) 매출 숫자가 부드럽게 카운팅 상승
            const float coinRollDuration = 0.68f;
            float elapsed = 0f;
            int lastNotifiedRevenue = displayedTodayRevenueWon;
            uiController?.NotifyInventoryRevenueChanged();

            while (elapsed < coinRollDuration)
            {
                if (npcPopulation == null || !npcPopulation.IsPaused)
                {
                    elapsed += Time.unscaledDeltaTime;
                }
                float t = Mathf.Clamp01(elapsed / coinRollDuration);
                float eased = 1f - Mathf.Pow(1f - t, 2.4f);
                int interpolated = Mathf.RoundToInt(Mathf.Lerp(startRevenueWon, targetRevenueWon, eased) / 10f) * 10;
                interpolated = Mathf.Clamp(interpolated, Mathf.Min(startRevenueWon, targetRevenueWon), Mathf.Max(startRevenueWon, targetRevenueWon));

                if (interpolated != lastNotifiedRevenue)
                {
                    displayedTodayRevenueWon = interpolated;
                    lastNotifiedRevenue = interpolated;
                    uiController?.NotifyInventoryRevenueChanged();
                }

                yield return null;
            }

            displayedTodayRevenueWon = ledger != null ? ledger.TodayRevenueWon : targetRevenueWon;
            displayedTodayUnitsSold = ledger != null ? ledger.TodayUnitsSold : targetUnitsSold;
            uiController?.NotifyInventoryRevenueChanged();

            // 코인 여운이 마무리될 때까지 짧게 대기 후 손님이 물건을 들고 퇴장
            yield return WaitUnpausedUnscaled(0.15f);
            while (npcPopulation != null && npcPopulation.IsPaused)
            {
                yield return null;
            }

            isCheckoutSoundInProgress = false;
            checkoutSoundAndRollCoroutine = null;

            if (pendingCompleteCustomerId >= 0)
            {
                npcPopulation?.TryCompleteCurrentCheckout(pendingCompleteCustomerId);
            }

            if (notifyStaffTaskDone)
            {
                uiController?.NotifyEmployeeTaskCompleted(StaffWorkRole.Checkout);
            }
        }

        private IEnumerator WaitUnpausedUnscaled(float durationSeconds)
        {
            float elapsed = 0f;
            while (elapsed < durationSeconds)
            {
                if (npcPopulation == null || !npcPopulation.IsPaused)
                {
                    elapsed += Time.unscaledDeltaTime;
                }
                yield return null;
            }
        }

        private void ResolveCounterObjects()
        {
            if (playerCamera == null ||
                !playerCamera.isActiveAndEnabled ||
                playerCamera.gameObject.name == "LobbyOverviewCamera" ||
                playerCamera.gameObject.name == "PosSettlementCamera")
            {
                Camera mainCam = Camera.main;
                if (mainCam != null &&
                    mainCam.isActiveAndEnabled &&
                    mainCam.gameObject.name != "LobbyOverviewCamera" &&
                    mainCam.gameObject.name != "PosSettlementCamera")
                {
                    playerCamera = mainCam;
                }
                else
                {
                    GameObject rigObj = GameObject.Find("PlayerRig");
                    if (rigObj != null)
                    {
                        Camera rigCam = rigObj.GetComponentInChildren<Camera>(true);
                        if (rigCam != null)
                        {
                            playerCamera = rigCam;
                        }
                    }

                    if (playerCamera == null || !playerCamera.isActiveAndEnabled)
                    {
                        Camera[] allCams = Camera.allCameras;
                        for (int i = 0; i < allCams.Length; i++)
                        {
                            Camera c = allCams[i];
                            if (c != null &&
                                c.isActiveAndEnabled &&
                                c.gameObject.name != "LobbyOverviewCamera" &&
                                c.gameObject.name != "PosSettlementCamera")
                            {
                                playerCamera = c;
                                break;
                            }
                        }
                    }
                }
            }

            if (cashRegisterTransform == null || !cashRegisterTransform.gameObject.activeInHierarchy)
            {
                GameObject regObj = GameObject.Find("Counter_CashRegister");
                if (regObj == null)
                {
                    regObj = GameObject.Find("Secondary_Counter_CashRegister");
                }
                if (regObj != null) cashRegisterTransform = regObj.transform;
            }

            if (counterMonitorTransform == null || !counterMonitorTransform.gameObject.activeInHierarchy)
            {
                GameObject monObj = GameObject.Find("Secondary_Counter_Monitor");
                if (monObj == null)
                {
                    monObj = GameObject.Find("Counter_Monitor");
                }
                if (monObj != null) counterMonitorTransform = monObj.transform;
            }

            if (manualCubeTransform == null)
            {
                GameObject manObj = GameObject.Find("Counter_ManualCube");
                if (manObj != null) manualCubeTransform = manObj.transform;
            }

            if (cashRegisterTransform != null && employeeRegisterTapTarget == null)
            {
                Transform existingTap = cashRegisterTransform.Find("Employee_RegisterTapPoint");
                if (existingTap == null)
                {
                    GameObject tapObj = new GameObject("Employee_RegisterTapPoint");
                    tapObj.transform.SetParent(cashRegisterTransform, false);
                    tapObj.transform.localPosition = new Vector3(0f, 0.16f, -0.06f);
                    tapObj.transform.localRotation = Quaternion.identity;
                    existingTap = tapObj.transform;
                }
                employeeRegisterTapTarget = existingTap;
            }

            if (employeeAnimation == null)
            {
                employeeAnimation = FindAnyObjectByType<NpcEmployeeAnimation>();
            }

            if (employeeAnimation != null && employeeAnimation.RegisterTarget == null && employeeRegisterTapTarget != null)
            {
                employeeAnimation.SetRegisterTarget(employeeRegisterTapTarget);
            }
        }

        private void OrientStaffTowardCounter(float deltaTime)
        {
            if (employeeAnimation == null || !employeeAnimation.isActiveAndEnabled || employeeAnimation.IsAngerGestureActive)
            {
                return;
            }

            NavMeshAgent agent = employeeAnimation.GetComponent<NavMeshAgent>();
            if (agent != null && agent.isActiveAndEnabled && agent.velocity.sqrMagnitude > 0.01f)
            {
                return;
            }

            Transform lookTarget = employeeRegisterTapTarget != null
                ? employeeRegisterTapTarget
                : (cashRegisterTransform != null ? cashRegisterTransform : counterMonitorTransform);
            if (lookTarget == null) return;

            Vector3 dir = lookTarget.position - employeeAnimation.transform.position;
            dir.y = 0f;
            if (dir.sqrMagnitude <= 0.001f) return;

            Quaternion desired = Quaternion.LookRotation(dir.normalized, Vector3.up);
            employeeAnimation.transform.rotation = Quaternion.RotateTowards(
                employeeAnimation.transform.rotation,
                desired,
                360f * Mathf.Max(0.001f, deltaTime));
        }

        private void TriggerStaffCheckoutAnimation()
        {
            ResolveCounterObjects();
            if (employeeAnimation == null || !employeeAnimation.isActiveAndEnabled || employeeAnimation.IsAngerGestureActive)
            {
                return;
            }

            Transform tapTarget = employeeRegisterTapTarget != null
                ? employeeRegisterTapTarget
                : (cashRegisterTransform != null ? cashRegisterTransform : counterMonitorTransform);
            if (tapTarget == null) return;

            if (employeeAnimation.RegisterTarget == null)
            {
                employeeAnimation.SetRegisterTarget(tapTarget);
            }

            Vector3 dir = tapTarget.position - employeeAnimation.transform.position;
            dir.y = 0f;
            if (dir.sqrMagnitude > 0.001f)
            {
                employeeAnimation.transform.rotation = Quaternion.LookRotation(dir.normalized, Vector3.up);
            }

            employeeAnimation.Play(NpcAnimationState.Checkout);
        }

        private void EnsureSharedCheckoutCounterLane()
        {
            if (npcPopulation == null || isCheckoutSoundInProgress || isCheckoutLaneConfigured)
            {
                return;
            }

            isCheckoutLaneConfigured = true;

            Transform checkoutWp = npcPopulation.transform.Find("Customer_Checkout");

            // 민수 계산대(Checkout_1, x=-6.20)를 점장·알바 공용 단일 계산대로 고정하고
            // 대기열 8개 슬롯을 겹침 없는 1.00m 간격(+1.10m 시작)으로 일괄 정렬한다.
            SetWaypointOnNavMesh(checkoutWp, new Vector3(SharedCheckoutX, 0f, SharedCheckoutZ));
            for (int i = 0; i < 8; i++)
            {
                Transform slotWp = npcPopulation.transform.Find($"QueueSlot_{i}");
                if (slotWp != null)
                {
                    SetWaypointOnNavMesh(slotWp, new Vector3(SharedCheckoutX + 1.10f + i * 1.00f, 0f, SharedCheckoutZ));
                }
            }

            Transform lookWp = npcPopulation.transform.Find("Checkout_LookTarget");
            if (lookWp == null)
            {
                GameObject lookObj = new GameObject("Checkout_LookTarget");
                lookObj.transform.SetParent(npcPopulation.transform, false);
                lookWp = lookObj.transform;
            }

            lookWp.position = ResolveCounterFocusPosition(
                cashRegisterTransform,
                counterMonitorTransform,
                new Vector3(-6.24f, 1.35f, -2.38f));
            npcPopulation.CheckoutLookTarget = lookWp;

            Transform itemSpotWp = npcPopulation.transform.Find("Checkout_ItemSpot");
            if (itemSpotWp == null)
            {
                GameObject spotObj = new GameObject("Checkout_ItemSpot");
                spotObj.transform.SetParent(npcPopulation.transform, false);
                itemSpotWp = spotObj.transform;
            }

            itemSpotWp.position = new Vector3(SharedCheckoutX, SharedCounterTopY, SharedCheckoutItemSpotZ);
            itemSpotWp.rotation = Quaternion.identity;
            itemSpotWp.localScale = Vector3.one;
            npcPopulation.CheckoutItemSpot = itemSpotWp;
        }

        private static Vector3 ResolveCounterFocusPosition(Transform registerTr, Transform monitorTr, Vector3 fallback)
        {
            if (registerTr != null && monitorTr != null)
            {
                Vector3 mid = (registerTr.position + monitorTr.position) * 0.5f;
                return new Vector3(mid.x, 1.35f, mid.z);
            }

            if (registerTr != null)
            {
                return new Vector3(registerTr.position.x, 1.35f, registerTr.position.z);
            }

            if (monitorTr != null)
            {
                return new Vector3(monitorTr.position.x, 1.35f, monitorTr.position.z);
            }

            return fallback;
        }

        private static void SetWaypointOnNavMesh(Transform wp, Vector3 desiredPos)
        {
            if (wp == null) return;
            wp.position = NavMesh.SamplePosition(desiredPos, out NavMeshHit hit, 1.5f, NavMesh.AllAreas)
                ? hit.position
                : desiredPos;
        }

        private bool IsPlayerLookingAtCounter(Transform registerTr, Transform monitorTr, bool hasWaitingCustomer)
        {
            ResolveCounterObjects();
            if (playerCamera == null) return false;
            if (registerTr == null && monitorTr == null) return false;

            float maxDist = Mathf.Clamp(playerPosInteractDistance, 0.8f, 2.05f);
            Ray ray = playerCamera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            RaycastHit[] hits = Physics.RaycastAll(ray, maxDist, ~0, QueryTriggerInteraction.Ignore);
            if (hits == null || hits.Length == 0) return false;

            Transform playerRoot = playerCamera.transform.root;
            float nearestDist = float.MaxValue;
            Transform nearestTr = null;

            for (int i = 0; i < hits.Length; i++)
            {
                Transform hitTr = hits[i].transform;
                if (hitTr == null) continue;
                if (playerRoot != null && (hitTr == playerRoot || hitTr.IsChildOf(playerRoot))) continue;

                if (hits[i].distance < nearestDist)
                {
                    nearestDist = hits[i].distance;
                    nearestTr = hitTr;
                }
            }

            if (nearestTr == null) return false;

            if (manualCubeTransform != null &&
                (nearestTr == manualCubeTransform || nearestTr.IsChildOf(manualCubeTransform)))
            {
                return false;
            }

            if (registerTr != null && (nearestTr == registerTr || nearestTr.IsChildOf(registerTr)))
            {
                return true;
            }

            if (monitorTr != null && (nearestTr == monitorTr || nearestTr.IsChildOf(monitorTr)))
            {
                return true;
            }

            return false;
        }

        private void EnsurePosPromptBadge()
        {
            if (posPromptBadgeObj != null && posPromptBadgeText != null) return;

            GameObject canvasObj = GameObject.Find("ManualInteractCanvas");
            if (canvasObj == null)
            {
                canvasObj = new GameObject("PosInteractCanvas");
                Canvas c = canvasObj.AddComponent<Canvas>();
                c.renderMode = RenderMode.ScreenSpaceOverlay;
                c.sortingOrder = 64;
                CanvasScaler scaler = canvasObj.AddComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920f, 1080f);
                scaler.matchWidthOrHeight = 0.5f;
            }

            Transform existing = canvasObj.transform.Find("PosCheckoutPromptBadge");
            if (existing != null)
            {
                posPromptBadgeObj = existing.gameObject;
                posPromptBadgeText = existing.GetComponentInChildren<Text>(true);
                return;
            }

            posPromptBadgeObj = new GameObject("PosCheckoutPromptBadge", typeof(RectTransform), typeof(Image));
            posPromptBadgeObj.transform.SetParent(canvasObj.transform, false);
            Image bg = posPromptBadgeObj.GetComponent<Image>();
            bg.color = new Color(0.06f, 0.18f, 0.22f, 0.94f);
            bg.raycastTarget = false;

            RectTransform rt = posPromptBadgeObj.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0f);
            rt.anchorMax = new Vector2(0.5f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.anchoredPosition = new Vector2(0f, 178f);
            rt.sizeDelta = new Vector2(620f, 52f);

            GameObject promptInner = new GameObject("PosPromptContent", typeof(RectTransform));
            promptInner.transform.SetParent(posPromptBadgeObj.transform, false);
            RectTransform innerRt = promptInner.GetComponent<RectTransform>();
            innerRt.anchorMin = new Vector2(0.5f, 0.5f);
            innerRt.anchorMax = new Vector2(0.5f, 0.5f);
            innerRt.pivot = new Vector2(0.5f, 0.5f);
            innerRt.anchoredPosition = Vector2.zero;
            innerRt.sizeDelta = new Vector2(1200f, 96f);
            innerRt.localScale = new Vector3(0.5f, 0.5f, 1f);

            GameObject txtObj = new GameObject("PosPromptText", typeof(RectTransform), typeof(Text));
            txtObj.transform.SetParent(promptInner.transform, false);
            RectTransform txtRt = txtObj.GetComponent<RectTransform>();
            txtRt.anchorMin = Vector2.zero;
            txtRt.anchorMax = Vector2.one;
            txtRt.pivot = new Vector2(0.5f, 0.5f);
            txtRt.anchoredPosition = Vector2.zero;
            txtRt.sizeDelta = Vector2.zero;

            posPromptBadgeText = txtObj.GetComponent<Text>();
            Text manualText = canvasObj.GetComponentInChildren<Text>(true);
            posPromptBadgeText.font = manualText != null && manualText.font != null
                ? manualText.font
                : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            posPromptBadgeText.fontSize = 38;
            posPromptBadgeText.fontStyle = FontStyle.Normal;
            posPromptBadgeText.alignment = TextAnchor.MiddleCenter;
            posPromptBadgeText.color = new Color(0.28f, 0.98f, 0.84f, 1f);
            posPromptBadgeText.raycastTarget = false;

            posPromptBadgeObj.SetActive(false);
        }

        private void SetPosPromptVisible(bool visible, string message)
        {
            if (!visible && posPromptBadgeObj == null) return;
            EnsurePosPromptBadge();
            if (posPromptBadgeObj == null) return;

            if (visible && posPromptBadgeText != null)
            {
                posPromptBadgeText.text = message;
            }

            if (posPromptBadgeObj.activeSelf != visible)
            {
                posPromptBadgeObj.SetActive(visible);
            }
        }

        private void EnsureInitialized()
        {
            if (ledger != null) return;
            ledger = new StoreInventoryLedger(StoreInventoryCatalog.CreateDefaultKoreanStoreItems());
            ApplyInitialStockSeeds();
            displayedTodayRevenueWon = ledger.TodayRevenueWon;
            displayedTodayUnitsSold = ledger.TodayUnitsSold;
            SyncInspectorMirror();
        }

        public void ResetForNewGame()
        {
            npcPopulation?.ResetForDayReplay();
            ResetCheckoutState();
            RestoreAllShelfVisuals();
            ledger = new StoreInventoryLedger(StoreInventoryCatalog.CreateDefaultKoreanStoreItems());
            ApplyInitialStockSeeds();
            IndexSceneShelfVisuals(syncLedgerCounts: true);
            EnsureNpcShelfProductsConfigured();
            ResetDayEvents(1);
            RefreshDayInventory();
        }

        public void BeginNextDay(int? explicitDayNumber = null)
        {
            EnsureInitialized();
            ResetCheckoutState();
            ledger.BeginNewDay();
            int targetDay = explicitDayNumber ?? (uiController != null ? uiController.CurrentDayNumber : 2);
            ResetDayEvents(targetDay);
            RefreshDayInventory();
        }

        internal DayStartCheckpoint CaptureDayStartCheckpoint()
        {
            EnsureInitialized();
            if (!isShelfVisualsIndexed) IndexSceneShelfVisuals(syncLedgerCounts: false);
            var shelfStates = new Dictionary<GameObject, bool>();
            foreach (List<GameObject> visuals in shelfVisualsByItemId.Values)
                foreach (GameObject visual in visuals)
                    if (visual != null) shelfStates[visual] = visual.activeSelf;
            return new DayStartCheckpoint(ledger.Copy(), shelfStates, saleRandomSeed);
        }

        internal void RestoreDayStartCheckpoint(DayStartCheckpoint checkpoint, int dayNumber)
        {
            // Removing customers and events can return reserved stock and reactivate shelf objects.
            // Finish that cleanup on the old state before applying the opening state.
            npcPopulation?.ResetForDayReplay();
            ResetCheckoutState();
            ResetDayEvents(dayNumber);
            ledger = checkpoint.Ledger.Copy();
            saleRandomSeed = checkpoint.SaleRandomSeed;
            foreach (var state in checkpoint.ShelfStates)
                if (state.Key != null) state.Key.SetActive(state.Value);
            RefreshDayInventory();
        }

        private void ResetCheckoutState()
        {
            if (checkoutSoundAndRollCoroutine != null)
            {
                StopCoroutine(checkoutSoundAndRollCoroutine);
                checkoutSoundAndRollCoroutine = null;
            }
            isCheckoutSoundInProgress = false;
            isCheckoutLaneConfigured = false;
            pendingCustomerPickedItemIds.Clear();
            customerHiddenShelfVisuals.Clear();
            staffCheckoutTimer = 0f;
            lastWaitingCustomerId = -1;
            waitingCheckoutCustomerId = -1;
            waitingCheckoutProductTag = string.Empty;
            SetPosPromptVisible(false, string.Empty);
        }

        private void ResetDayEvents(int dayNumber)
        {
            EnsureCleanlinessController();
            EnsureDailyEventsController();
            cleanlinessController?.ResetForDay(dayNumber);
            dailyEventsController?.ResetForDay(dayNumber);
        }

        private void RefreshDayInventory()
        {
            displayedTodayRevenueWon = ledger.TodayRevenueWon;
            displayedTodayUnitsSold = ledger.TodayUnitsSold;
            todayOutOfStockWalkoutCount = 0;
            todayMessyShelfWalkoutCount = 0;
            todayCheckoutTimeoutWalkoutCount = 0;
            SyncInspectorMirror();
            SaveSalesLogToDisk();
        }

        public int ActiveSpillCount => cleanlinessController != null ? cleanlinessController.ActiveSpillCount : 0;

        public StoreDailyEventsController DailyEventsController => EnsureDailyEventsController();

        public StoreDailyEventsController EnsureDailyEventsController()
        {
            EnsureCleanlinessController();
            if (dailyEventsController == null)
            {
                dailyEventsController = GetComponent<StoreDailyEventsController>();
                if (dailyEventsController == null)
                {
                    dailyEventsController = gameObject.AddComponent<StoreDailyEventsController>();
                }
            }

            dailyEventsController.Initialize(this, uiController, npcPopulation, cleanlinessController);
            return dailyEventsController;
        }

        public void RecordBonusSaleWon(string itemId, string displayName, int amountWon)
        {
            EnsureInitialized();
            if (amountWon <= 0) return;
            ledger.RecordBonusRevenue(amountWon);
            if (!isCheckoutSoundInProgress)
            {
                displayedTodayRevenueWon = ledger.TodayRevenueWon;
                displayedTodayUnitsSold = ledger.TodayUnitsSold;
            }
            SyncInspectorMirror();
            SaveSalesLogToDisk();
            uiController?.NotifyInventoryRevenueChanged();
        }

        public bool IsCategoryMessedUp(StoreItemCategory category)
        {
            EnsureInitialized();
            return ledger.IsCategorySuspendedByMess(category);
        }

        public bool SuspendCategoryStockForMess(StoreItemCategory category)
        {
            EnsureInitialized();
            bool changed = ledger.SuspendCategoryStockForMess(category);
            if (changed)
            {
                SyncInspectorMirror();
            }
            return changed;
        }

        public bool RestoreCategoryStockAfterMess(StoreItemCategory category)
        {
            EnsureInitialized();
            bool changed = ledger.RestoreCategoryStockAfterMess(category);
            if (changed)
            {
                SyncInspectorMirror();
            }
            return changed;
        }

        public bool HasStockInCategory(StoreItemCategory category)
        {
            EnsureInitialized();
            IReadOnlyList<StoreItemRecord> all = ledger.Items;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].Category == category && all[i].CurrentStock > 0)
                {
                    return true;
                }
            }
            return false;
        }

        public bool TryPickupRealShelfProductForEvent(
            StoreItemCategory category,
            out string itemId,
            out string displayName,
            out int unitPriceWon,
            out GameObject hiddenShelfVisual)
        {
            EnsureInitialized();
            if (!isShelfVisualsIndexed)
            {
                IndexSceneShelfVisuals(syncLedgerCounts: false);
            }

            itemId = null;
            displayName = string.Empty;
            unitPriceWon = 0;
            hiddenShelfVisual = null;

            string tag = StoreInventoryCatalog.GetCategoryTag(category);
            saleRandomSeed = unchecked(saleRandomSeed * 1103515245 + 12345 + Time.frameCount * 17);
            if (!ledger.TryPickupFromShelfByTag(tag, saleRandomSeed, out StoreItemRecord picked))
            {
                return false;
            }

            hiddenShelfVisual = HideOneShelfVisual(picked.ItemId, picked.Category);
            itemId = picked.ItemId;
            displayName = picked.DisplayName;
            unitPriceWon = picked.UnitPriceWon;
            SyncInspectorMirror();
            return true;
        }

        public void ReturnEventPickedShelfItem(string itemId, GameObject hiddenShelfVisual)
        {
            EnsureInitialized();
            if (!string.IsNullOrEmpty(itemId))
            {
                ledger.ReturnPickedItemToShelf(itemId);
            }
            if (hiddenShelfVisual != null)
            {
                hiddenShelfVisual.SetActive(true);
            }
            SyncInspectorMirror();
        }

        public bool CommitEventPickedItemCheckout(
            string itemId,
            int customerId,
            bool byEmployee,
            out string soldDisplayName,
            out int revenueWon)
        {
            EnsureInitialized();
            soldDisplayName = string.Empty;
            revenueWon = 0;
            if (string.IsNullOrEmpty(itemId)) return false;

            int dayNum = uiController != null ? Mathf.Max(1, uiController.CurrentDayNumber) : 1;
            string clockText = uiController != null
                ? StoreDayTimeRules.FormatGameClockStepped(uiController.CurrentGameHour, 10)
                : "08:00";
            string actorCode = byEmployee ? "STAFF" : "PLAYER";
            int startDisplayedRevenueWon = displayedTodayRevenueWon;

            if (!ledger.CommitPickedItemCheckout(
                    itemId,
                    dayNum,
                    customerId,
                    actorCode,
                    clockText,
                    out StoreItemRecord soldItem,
                    out revenueWon))
            {
                return false;
            }

            soldDisplayName = soldItem.DisplayName;
            SyncInspectorMirror();
            SaveSalesLogToDisk();
            ItemSold?.Invoke(soldItem, revenueWon);

            if (byEmployee)
            {
                TriggerStaffCheckoutAnimation();
            }

            TriggerCheckoutAudioAndRevenueRoll(
                startDisplayedRevenueWon,
                ledger.TodayRevenueWon,
                ledger.TodayUnitsSold,
                pendingCompleteCustomerId: -1,
                notifyStaffTaskDone: byEmployee);
            return true;
        }

        public int ApplyCleanlinessPenaltyWon(int amountWon)
        {
            EnsureInitialized();
            int deducted = ledger.ApplyCleanlinessPenalty(amountWon);
            if (!isCheckoutSoundInProgress)
            {
                displayedTodayRevenueWon = ledger.TodayRevenueWon;
            }
            SyncInspectorMirror();
            SaveSalesLogToDisk();
            uiController?.NotifyInventoryRevenueChanged();
            return deducted;
        }

        public bool TryResolveMostNeededRestockCategory(out StoreItemCategory bestCategory)
        {
            EnsureInitialized();
            bestCategory = StoreItemCategory.Snack;
            if (ledger == null || ledger.Items == null || ledger.Items.Count == 0)
            {
                return false;
            }

            StoreItemCategory[] candidates =
            {
                StoreItemCategory.Snack,
                StoreItemCategory.Ramen,
                StoreItemCategory.Daily,
                StoreItemCategory.IceCream,
                StoreItemCategory.Drink,
                StoreItemCategory.FreshFood
            };

            bool found = false;
            int bestDeficit = -1;
            float bestRatio = float.MaxValue;
            int bestStock = int.MaxValue;

            for (int c = 0; c < candidates.Length; c++)
            {
                StoreItemCategory cat = candidates[c];
                if (ledger.IsCategorySuspendedByMess(cat)) continue;
                int curTotal = 0;
                int maxTotal = 0;
                int deficitTotal = 0;
                IReadOnlyList<StoreItemRecord> all = ledger.Items;
                for (int i = 0; i < all.Count; i++)
                {
                    StoreItemRecord r = all[i];
                    if (r.Category != cat) continue;
                    curTotal += r.CurrentStock;
                    maxTotal += Mathf.Max(1, r.MaxStock);
                    if (r.CurrentStock < r.MaxStock)
                    {
                        deficitTotal += r.MaxStock - r.CurrentStock;
                    }
                }

                if (maxTotal <= 0) continue;
                float ratio = (float)curTotal / maxTotal;
                bool better = !found ||
                              deficitTotal > bestDeficit ||
                              (deficitTotal == bestDeficit && (ratio < bestRatio - 0.001f || (Mathf.Abs(ratio - bestRatio) <= 0.001f && curTotal < bestStock)));
                if (better)
                {
                    found = true;
                    bestCategory = cat;
                    bestDeficit = deficitTotal;
                    bestRatio = ratio;
                    bestStock = curTotal;
                }
            }

            return true;
        }

        public bool TryGetNearestSpillPosition(Vector3 fromPosition, out Vector3 spillPosition, out int spillId)
        {
            EnsureCleanlinessController();
            if (cleanlinessController != null)
            {
                return cleanlinessController.TryGetNearestSpillPosition(fromPosition, out spillPosition, out spillId);
            }

            spillPosition = Vector3.zero;
            spillId = -1;
            return false;
        }

        public bool TryCleanSpillByEmployee(int spillId, Vector3 employeePosition, out int remainingSpills)
        {
            EnsureCleanlinessController();
            if (cleanlinessController != null)
            {
                return cleanlinessController.TryCleanSpillByEmployee(spillId, employeePosition, out remainingSpills);
            }

            remainingSpills = 0;
            return false;
        }

        public bool UpdateEmployeeSpillCleaning(int spillId, Vector3 employeePosition, float progress01, bool isCleaning)
        {
            EnsureCleanlinessController();
            if (cleanlinessController != null)
            {
                return cleanlinessController.UpdateEmployeeSpillCleaning(spillId, employeePosition, progress01, isCleaning);
            }

            return false;
        }

        public void SetEmployeeSweepAudioActive(bool active)
        {
            EnsureCleanlinessController();
            cleanlinessController?.SetEmployeeSweepAudioActive(active);
        }

        private void EnsureCleanlinessController()
        {
            if (cleanlinessController == null)
            {
                cleanlinessController = GetComponent<StoreCleanlinessEventController>();
                if (cleanlinessController == null)
                {
                    cleanlinessController = gameObject.AddComponent<StoreCleanlinessEventController>();
                }
            }

            cleanlinessController.Initialize(this, uiController, npcPopulation);
        }

        public StoreCustomerQuestionController EnsureCustomerQuestionController()
        {
            if (customerQuestionController == null)
            {
                customerQuestionController = FindAnyObjectByType<StoreCustomerQuestionController>();
                if (customerQuestionController == null)
                {
                    customerQuestionController = gameObject.AddComponent<StoreCustomerQuestionController>();
                }
            }

            customerQuestionController.Initialize(this, uiController, npcPopulation, null);
            return customerQuestionController;
        }

        /// <summary>
        /// 각 카테고리 실제 3D 매대 상단 중앙 좌표를 반환한다(1~7번 매대 번호표 배치용).
        /// </summary>
        public bool TryGetCategoryShelfTopPosition(StoreItemCategory category, out Vector3 worldPos)
        {
            worldPos = Vector3.zero;
            if (!isShelfVisualsIndexed)
            {
                IndexSceneShelfVisuals(syncLedgerCounts: false);
            }

            // 1. 실제 매대 루트 오브젝트가 있으면 해당 렌더러 바운드 상단 중앙 우선 사용
            string[] shelfCandidates;
            float heightLift = 0.28f;
            switch (category)
            {
                case StoreItemCategory.Drink:
                    // WalkIn_and_Storage는 창고 벽체까지 포함할 수 있으므로 음료 상품 바운드(2단계) 우선 사용
                    shelfCandidates = new[] { "Beverage_Fridge", "Drink_Shelf" };
                    heightLift = 0.36f;
                    break;
                case StoreItemCategory.Snack:
                    shelfCandidates = new[] { "Snack_Shelf" };
                    break;
                case StoreItemCategory.Ramen:
                    shelfCandidates = new[] { "Ramen_Shelf" };
                    break;
                case StoreItemCategory.Daily:
                    shelfCandidates = new[] { "DailyGoods_Shelf" };
                    break;
                case StoreItemCategory.IceCream:
                    shelfCandidates = new[] { "IceCream_Freezer" };
                    heightLift = 0.45f;
                    break;
                case StoreItemCategory.FreshFood:
                    shelfCandidates = new[] { "HotFood_Showcase", "HotFood" };
                    heightLift = 0.42f;
                    break;
                case StoreItemCategory.Cigarette:
                default:
                    shelfCandidates = Array.Empty<string>();
                    heightLift = 0.30f;
                    break;
            }

            for (int i = 0; i < shelfCandidates.Length; i++)
            {
                GameObject shelfObj = GameObject.Find(shelfCandidates[i]);
                if (shelfObj == null) continue;
                if (TryComputeRendererBounds(shelfObj, out Bounds bounds))
                {
                    worldPos = new Vector3(
                        bounds.center.x,
                        Mathf.Clamp(bounds.max.y + heightLift, 1.45f, 2.55f),
                        bounds.center.z);
                    return true;
                }
            }

            // 2. 카테고리 실제 3D 상품들의 바운드 상단 중앙 사용 (특히 카운터 뒤 담배 진열대)
            if (shelfVisualsByCategory.TryGetValue(category, out List<GameObject> items) && items != null && items.Count > 0)
            {
                bool hasBounds = false;
                Bounds combined = default;
                for (int i = 0; i < items.Count; i++)
                {
                    if (items[i] == null) continue;
                    if (!TryComputeRendererBounds(items[i], out Bounds itemBounds)) continue;
                    if (!hasBounds)
                    {
                        combined = itemBounds;
                        hasBounds = true;
                    }
                    else
                    {
                        combined.Encapsulate(itemBounds);
                    }
                }

                if (hasBounds)
                {
                    worldPos = new Vector3(
                        combined.center.x,
                        Mathf.Clamp(combined.max.y + heightLift, 1.45f, 2.55f),
                        combined.center.z);
                    return true;
                }
            }

            // 3. 최후 폴백: 픽업 지점 상단
            Transform pickup = ResolveOrCreateCategoryPickupTransform(category);
            if (pickup != null)
            {
                worldPos = pickup.position + Vector3.up * 2.15f;
                return true;
            }

            return false;
        }

        private static bool TryComputeRendererBounds(GameObject root, out Bounds bounds)
        {
            bounds = default;
            if (root == null) return false;
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            bool found = false;
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null || !r.enabled) continue;
                if (!found)
                {
                    bounds = r.bounds;
                    found = true;
                }
                else
                {
                    bounds.Encapsulate(r.bounds);
                }
            }
            return found;
        }

        public bool RecordSale(string itemId, int quantity = 1)
        {
            EnsureInitialized();
            int startRevenue = displayedTodayRevenueWon;
            if (!ledger.TrySellItem(itemId, quantity, out int revenueWon))
            {
                return false;
            }

            if (ledger.TryGetItem(itemId, out StoreItemRecord rec))
            {
                for (int i = 0; i < quantity; i++)
                {
                    HideOneShelfVisual(itemId, rec.Category);
                }
                SyncInspectorMirror();
                SaveSalesLogToDisk();
                ItemSold?.Invoke(rec, revenueWon);
            }
            else
            {
                SyncInspectorMirror();
                SaveSalesLogToDisk();
            }
            TriggerCheckoutAudioAndRevenueRoll(startRevenue, ledger.TodayRevenueWon, ledger.TodayUnitsSold);
            return true;
        }

        public bool TryDamageStock(string itemId, out StoreItemRecord damaged)
        {
            EnsureInitialized();
            if (!isShelfVisualsIndexed) IndexSceneShelfVisuals(syncLedgerCounts: false);
            if (!ledger.TryDamageOne(itemId, out damaged)) return false;
            HideOneShelfVisual(damaged.ItemId, damaged.Category, allowCategoryFallback: false);
            SyncInspectorMirror();
            return true;
        }

        public bool RecordRestock(string itemId, int quantity = 3)
        {
            EnsureInitialized();
            int beforeStock = ledger.TryGetItem(itemId, out StoreItemRecord beforeRec) ? beforeRec.CurrentStock : 0;
            if (!ledger.RestockItem(itemId, quantity))
            {
                return false;
            }

            int afterStock = ledger.TryGetItem(itemId, out StoreItemRecord afterRec) ? afterRec.CurrentStock : beforeStock;
            int added = Mathf.Max(0, afterStock - beforeStock);
            if (added > 0 && afterRec != null)
            {
                RestoreShelfVisuals(itemId, afterRec.Category, added);
            }

            SyncInspectorMirror();
            return true;
        }

        public int RecordRestockByTag(string tagOrCategory, int maxAddTotal = 12)
        {
            EnsureInitialized();
            int added = ledger.RestockCategoryToCap(tagOrCategory, maxAddTotal);
            if (added > 0)
            {
                if (StoreInventoryCatalog.TryParseCategoryTag(tagOrCategory, out StoreItemCategory cat))
                {
                    RestoreShelfVisuals(null, cat, added);
                }
                SyncInspectorMirror();
            }
            return added;
        }

        private void IndexSceneShelfVisuals(bool syncLedgerCounts)
        {
            EnsureInitialized();
            shelfVisualsByItemId.Clear();
            shelfVisualsByCategory.Clear();

            GameObject shelfRoot = GameObject.Find("Store_RealSellableItems");
            if (shelfRoot == null)
            {
                isShelfVisualsIndexed = false;
                return;
            }

            Transform rootTr = shelfRoot.transform;
            Transform[] allTransforms = rootTr.GetComponentsInChildren<Transform>(true);
            HashSet<GameObject> registered = new HashSet<GameObject>();

            for (int i = 0; i < allTransforms.Length; i++)
            {
                Transform tr = allTransforms[i];
                if (tr == null || tr == rootTr) continue;

                string cleanedName = CleanCatalogObjectName(tr.name);
                if (!ledger.TryGetItem(cleanedName, out StoreItemRecord rec)) continue;

                // 부모가 이미 같은 상품 루트로 등록되어 있으면 자식 메시는 중복 등록하지 않는다.
                if (tr.parent != null && registered.Contains(tr.parent.gameObject)) continue;

                GameObject go = tr.gameObject;
                if (!registered.Add(go)) continue;

                if (!shelfVisualsByItemId.TryGetValue(rec.ItemId, out List<GameObject> itemList))
                {
                    itemList = new List<GameObject>();
                    shelfVisualsByItemId[rec.ItemId] = itemList;
                }
                itemList.Add(go);

                if (!shelfVisualsByCategory.TryGetValue(rec.Category, out List<GameObject> catList))
                {
                    catList = new List<GameObject>();
                    shelfVisualsByCategory[rec.Category] = catList;
                }
                catList.Add(go);
            }

            if (syncLedgerCounts && shelfVisualsByItemId.Count > 0)
            {
                foreach (KeyValuePair<string, List<GameObject>> kv in shelfVisualsByItemId)
                {
                    int activeCount = 0;
                    for (int i = 0; i < kv.Value.Count; i++)
                    {
                        if (kv.Value[i] != null && kv.Value[i].activeSelf)
                        {
                            activeCount++;
                        }
                    }

                    if (activeCount > 0)
                    {
                        ledger.SetInitialStock(kv.Key, activeCount);
                    }
                }
            }

            isShelfVisualsIndexed = true;
        }

        private GameObject HideOneShelfVisual(string itemId, StoreItemCategory category, bool allowCategoryFallback = true)
        {
            if (!string.IsNullOrEmpty(itemId) &&
                shelfVisualsByItemId.TryGetValue(itemId, out List<GameObject> itemList))
            {
                for (int i = itemList.Count - 1; i >= 0; i--)
                {
                    GameObject go = itemList[i];
                    if (go != null && go.activeSelf)
                    {
                        go.SetActive(false);
                        return go;
                    }
                }
            }

            if (allowCategoryFallback && shelfVisualsByCategory.TryGetValue(category, out List<GameObject> catList))
            {
                for (int i = catList.Count - 1; i >= 0; i--)
                {
                    GameObject go = catList[i];
                    if (go != null && go.activeSelf)
                    {
                        go.SetActive(false);
                        return go;
                    }
                }
            }

            return null;
        }

        private void RestoreShelfVisuals(string itemId, StoreItemCategory category, int count)
        {
            int remaining = Mathf.Max(0, count);
            if (remaining == 0) return;

            if (!string.IsNullOrEmpty(itemId) &&
                shelfVisualsByItemId.TryGetValue(itemId, out List<GameObject> itemList))
            {
                for (int i = 0; i < itemList.Count && remaining > 0; i++)
                {
                    GameObject go = itemList[i];
                    if (go != null && !go.activeSelf)
                    {
                        go.SetActive(true);
                        remaining--;
                    }
                }
            }

            if (remaining > 0 && shelfVisualsByCategory.TryGetValue(category, out List<GameObject> catList))
            {
                for (int i = 0; i < catList.Count && remaining > 0; i++)
                {
                    GameObject go = catList[i];
                    if (go != null && !go.activeSelf)
                    {
                        go.SetActive(true);
                        remaining--;
                    }
                }
            }
        }

        private void RestoreAllShelfVisuals()
        {
            foreach (KeyValuePair<StoreItemCategory, List<GameObject>> kv in shelfVisualsByCategory)
            {
                List<GameObject> list = kv.Value;
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i] != null && !list[i].activeSelf)
                    {
                        list[i].SetActive(true);
                    }
                }
            }
        }

        /// <summary>
        /// SJM_UI_Work 씬의 NpcPopulationController.products 배열이 비어 있거나 pickupLocation이 미지정일 때
        /// 실제 7개 카테고리 매대 위치로 런타임 자동 연결하여 손님이 실제 매대로 걸어가 물건을 집고,
        /// 재고가 0 이하이면 구매 없이 퇴장하도록 보장한다.
        /// </summary>
        private void EnsureNpcShelfProductsConfigured()
        {
            if (npcPopulation == null || isNpcProductsConfigured) return;

            Type npcType = npcPopulation.GetType();
            FieldInfo productsField = npcType.GetField("products", BindingFlags.Instance | BindingFlags.NonPublic);
            if (productsField == null) return;

            Type optionType = productsField.FieldType.GetElementType();
            if (optionType == null) return;

            FieldInfo catField = optionType.GetField("category", BindingFlags.Instance | BindingFlags.Public);
            FieldInfo nameField = optionType.GetField("productName", BindingFlags.Instance | BindingFlags.Public);
            FieldInfo pickupField = optionType.GetField("pickupLocation", BindingFlags.Instance | BindingFlags.Public);
            FieldInfo visualPrefabField = optionType.GetField("visualPrefab", BindingFlags.Instance | BindingFlags.Public);
            FieldInfo shelfItemField = optionType.GetField("shelfItem", BindingFlags.Instance | BindingFlags.Public);
            FieldInfo unstockedField = optionType.GetField("unstocked", BindingFlags.Instance | BindingFlags.Public);
            FieldInfo shelfLookField = optionType.GetField("shelfLookTarget", BindingFlags.Instance | BindingFlags.Public);
            if (catField == null || nameField == null || pickupField == null) return;

            (ProductCategory cat, StoreItemCategory storeCat, string optionName, string templateItemId)[] defaults =
            {
                (ProductCategory.Drink, StoreItemCategory.Drink, "P_RSG_WaterBottle", "P_RSG_WaterBottle"),
                (ProductCategory.Snack, StoreItemCategory.Snack, "Chocolate_Bar_1", "Chocolate_Bar_1"),
                (ProductCategory.Ramen, StoreItemCategory.Ramen, "SM_Cook_PhoBowl_Full_01", "SM_Cook_PhoBowl_Full_01"),
                (ProductCategory.Daily, StoreItemCategory.Daily, "SM_Cook_NapkinBox_01", "SM_Cook_NapkinBox_01"),
                (ProductCategory.IceCream, StoreItemCategory.IceCream, "Vanilla_Ice_Cream_1", "Vanilla_Ice_Cream_1"),
                (ProductCategory.FreshFood, StoreItemCategory.FreshFood, "Hambuger", "Hambuger"),
                (ProductCategory.Cigarette, StoreItemCategory.Cigarette, "CigPack", "CigPack"),
                (ProductCategory.Drink, StoreItemCategory.Drink, "P_RSG_WaterBottle#2", "P_RSG_WaterBottle"),
                (ProductCategory.Snack, StoreItemCategory.Snack, "Chocolate_Bar_1#2", "Chocolate_Bar_1"),
                (ProductCategory.Ramen, StoreItemCategory.Ramen, "SM_Cook_PhoBowl_Full_01#2", "SM_Cook_PhoBowl_Full_01")
            };

            Array existing = productsField.GetValue(npcPopulation) as Array;
            Array targetArray = Array.CreateInstance(optionType, defaults.Length);

            for (int i = 0; i < defaults.Length; i++)
            {
                object option = (existing != null && i < existing.Length)
                    ? existing.GetValue(i)
                    : Activator.CreateInstance(optionType);

                catField.SetValue(option, defaults[i].cat);
                nameField.SetValue(option, defaults[i].optionName);
                Transform pickupTr = ResolveOrCreateCategoryPickupTransform(defaults[i].storeCat);
                if (pickupTr != null)
                {
                    pickupField.SetValue(option, pickupTr);
                }

                Transform lookTr = ResolveOrCreateCategoryShelfLookTarget(defaults[i].storeCat, pickupTr);
                if (shelfLookField != null && lookTr != null)
                {
                    shelfLookField.SetValue(option, lookTr);
                }

                // 임시 큐브(ProductBox) 대신 실제 매대 3D 물건 복제 템플릿을 손님 휴대용 프리팹으로 연결
                if (visualPrefabField != null)
                {
                    GameObject carriedTemplate = GetOrCreateCarriedTemplate(defaults[i].storeCat, defaults[i].templateItemId);
                    if (carriedTemplate != null)
                    {
                        visualPrefabField.SetValue(option, carriedTemplate);
                    }
                }

                // 단일 오브젝트가 아닌 실제 매대 전체 재고(CanTakeFromShelf)로 품절 판정
                if (shelfItemField != null)
                {
                    shelfItemField.SetValue(option, null);
                }

                if (unstockedField != null)
                {
                    unstockedField.SetValue(option, false);
                }

                targetArray.SetValue(option, i);
            }

            productsField.SetValue(npcPopulation, targetArray);
            EnsureBrowsingWaypointsAligned();
            isNpcProductsConfigured = true;
        }

        private Transform ResolveOrCreateCategoryShelfLookTarget(StoreItemCategory category, Transform pickupTr)
        {
            if (runtimeShelfLookTargets.TryGetValue(category, out Transform cached) && cached != null)
            {
                return cached;
            }

            if (!shelfVisualsByCategory.TryGetValue(category, out List<GameObject> items) || items == null || items.Count == 0)
            {
                return null;
            }

            Vector3 sumAll = Vector3.zero;
            int countAll = 0;
            Vector3 sumNear = Vector3.zero;
            int countNear = 0;
            Vector2 pickupXZ = pickupTr != null ? new Vector2(pickupTr.position.x, pickupTr.position.z) : Vector2.zero;
            float nearRadius = category == StoreItemCategory.Cigarette ? 4.2f : 3.2f;

            for (int i = 0; i < items.Count; i++)
            {
                if (items[i] == null) continue;
                Vector3 pos = items[i].transform.position;
                sumAll += pos;
                countAll++;

                if (pickupTr != null)
                {
                    Vector2 itemXZ = new Vector2(pos.x, pos.z);
                    if (Vector2.Distance(itemXZ, pickupXZ) <= nearRadius)
                    {
                        sumNear += pos;
                        countNear++;
                    }
                }
            }

            if (countAll == 0) return null;

            Vector3 avg = countNear > 0 ? (sumNear / countNear) : (sumAll / countAll);
            avg.y = category == StoreItemCategory.Cigarette
                ? Mathf.Clamp(avg.y, 1.15f, 1.65f)
                : Mathf.Clamp(avg.y, 0.85f, 1.45f);

            GameObject lookObj = new GameObject($"ShelfLookTarget_{category}");
            lookObj.transform.SetParent(transform, false);
            lookObj.transform.position = avg;
            runtimeShelfLookTargets[category] = lookObj.transform;
            return lookObj.transform;
        }

        private void EnsureBrowsingWaypointsAligned()
        {
            if (npcPopulation == null) return;

            (string waypointName, StoreItemCategory targetCat)[] mapping =
            {
                ("BrowseWaypoint_0", StoreItemCategory.Snack),
                ("BrowseWaypoint_1", StoreItemCategory.Ramen),
                ("BrowseWaypoint_2", StoreItemCategory.Daily),
                ("BrowseWaypoint_3", StoreItemCategory.IceCream)
            };

            for (int i = 0; i < mapping.Length; i++)
            {
                Transform wp = npcPopulation.transform.Find(mapping[i].waypointName);
                if (wp == null) continue;

                SetWaypointOnNavMesh(wp, wp.position);

                if (runtimeShelfLookTargets.TryGetValue(mapping[i].targetCat, out Transform lookTarget) && lookTarget != null)
                {
                    Vector3 flatDir = lookTarget.position - wp.position;
                    flatDir.y = 0f;
                    if (flatDir.sqrMagnitude > 0.0025f)
                    {
                        wp.rotation = Quaternion.LookRotation(flatDir.normalized, Vector3.up);
                    }
                }
            }
        }

        private GameObject GetOrCreateCarriedTemplate(StoreItemCategory category, string preferredItemId)
        {
            if (carriedTemplateByCategory.TryGetValue(category, out GameObject existing) && existing != null)
            {
                return existing;
            }

            GameObject sourceObj = null;
            if (!string.IsNullOrEmpty(preferredItemId) &&
                shelfVisualsByItemId.TryGetValue(preferredItemId, out List<GameObject> prefList) &&
                prefList.Count > 0)
            {
                sourceObj = prefList[0];
            }
            else if (shelfVisualsByCategory.TryGetValue(category, out List<GameObject> catList) && catList.Count > 0)
            {
                sourceObj = catList[0];
            }

            if (sourceObj == null)
            {
                return null;
            }

            if (carriedTemplatesRoot == null)
            {
                carriedTemplatesRoot = new GameObject("CustomerCarriedTemplates");
                carriedTemplatesRoot.transform.SetParent(transform, false);
                // 부모만 비활성화하고 자식 템플릿은 activeSelf=true를 유지해야 Instantiate 시 바로 표시됨
                carriedTemplatesRoot.SetActive(false);
            }

            GameObject template = Instantiate(sourceObj, carriedTemplatesRoot.transform);
            template.name = $"CarriedTemplate_{category}";
            template.SetActive(true);
            template.transform.localPosition = Vector3.zero;
            template.transform.localRotation = Quaternion.identity;
            template.transform.localScale = sourceObj.transform.lossyScale;

            Collider[] cols = template.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cols.Length; i++)
            {
                Destroy(cols[i]);
            }

            Rigidbody[] bodies = template.GetComponentsInChildren<Rigidbody>(true);
            for (int i = 0; i < bodies.Length; i++)
            {
                Destroy(bodies[i]);
            }

            carriedTemplateByCategory[category] = template;
            return template;
        }

        private Transform ResolveOrCreateCategoryPickupTransform(StoreItemCategory category)
        {
            if (runtimeShelfPickupPoints.TryGetValue(category, out Transform cached) && cached != null)
            {
                return cached;
            }

            // 담배는 계산대 뒤편 벽면에 진열되어 있으므로, 손님이 카운터 뒤로 넘어오지 않고
            // 공용 계산대 앞(손님 측)에 서서 카운터 너머 담배 진열대를 가리키며 주문하도록 고정한다.
            if (category == StoreItemCategory.Cigarette)
            {
                Vector3 desiredPos = new Vector3(SharedCheckoutX + 0.55f, 0f, SharedCheckoutZ + 0.15f);
                Vector3 finalPos = desiredPos;

                if (NavMesh.SamplePosition(desiredPos, out NavMeshHit hit, 1.0f, NavMesh.AllAreas) &&
                    hit.position.z >= SharedCheckoutZ - 0.25f)
                {
                    finalPos = hit.position;
                }
                else
                {
                    Vector3 fallbackFront = new Vector3(SharedCheckoutX, 0f, SharedCheckoutZ);
                    if (NavMesh.SamplePosition(fallbackFront, out NavMeshHit fallbackHit, 1.0f, NavMesh.AllAreas) &&
                        fallbackHit.position.z >= SharedCheckoutZ - 0.25f)
                    {
                        finalPos = fallbackHit.position;
                    }
                    else
                    {
                        finalPos = fallbackFront;
                    }
                }

                GameObject cigWpObj = new GameObject("CustomerPickup_Cigarette");
                cigWpObj.transform.SetParent(transform, false);
                cigWpObj.transform.position = finalPos;
                runtimeShelfPickupPoints[category] = cigWpObj.transform;
                return cigWpObj.transform;
            }

            // 1. OpenAI Voice Integration의 실제 진열 구역 목적지가 있으면 우선 활용
            Transform voiceTarget = TryFindVoiceRestockDestination(category);
            if (voiceTarget != null)
            {
                runtimeShelfPickupPoints[category] = voiceTarget;
                return voiceTarget;
            }

            // 2. 씬에 배치된 실제 3D 상품들의 중심 좌표를 NavMesh 바닥으로 투영해 픽업 포인트 생성
            if (shelfVisualsByCategory.TryGetValue(category, out List<GameObject> items) && items.Count > 0)
            {
                Vector3 sum = Vector3.zero;
                int count = 0;
                for (int i = 0; i < items.Count; i++)
                {
                    if (items[i] != null)
                    {
                        sum += items[i].transform.position;
                        count++;
                    }
                }

                if (count > 0)
                {
                    Vector3 center = sum / count;
                    Vector3 samplePos = new Vector3(center.x, 0.2f, center.z);
                    Vector3 finalPos = NavMesh.SamplePosition(samplePos, out NavMeshHit hit, 3.0f, NavMesh.AllAreas)
                        ? hit.position
                        : new Vector3(center.x, 0f, center.z);

                    GameObject wpObj = new GameObject($"CustomerPickup_{category}");
                    wpObj.transform.SetParent(transform, false);
                    wpObj.transform.position = finalPos;
                    runtimeShelfPickupPoints[category] = wpObj.transform;
                    return wpObj.transform;
                }
            }

            return null;
        }

        private static Transform TryFindVoiceRestockDestination(StoreItemCategory category)
        {
            string fieldName;
            switch (category)
            {
                case StoreItemCategory.Drink: fieldName = "restockWalkInDestination"; break;
                case StoreItemCategory.Snack: fieldName = "restockSnackDestination"; break;
                case StoreItemCategory.Ramen: fieldName = "restockRamenDestination"; break;
                case StoreItemCategory.Daily: fieldName = "restockDailyGoodsDestination"; break;
                case StoreItemCategory.IceCream: fieldName = "restockIceCreamDestination"; break;
                case StoreItemCategory.FreshFood: fieldName = "restockHotFoodDestination"; break;
                case StoreItemCategory.Cigarette:
                default: return null;
            }

            Type voiceType = Type.GetType("EmployeeVoice.VoiceMovementIntegration, Assembly-CSharp");
            if (voiceType == null) return null;

            UnityEngine.Object found = FindAnyObjectByType(voiceType);
            if (!(found is MonoBehaviour mb)) return null;

            FieldInfo field = voiceType.GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            return field != null ? field.GetValue(mb) as Transform : null;
        }

        private static string CleanCatalogObjectName(string rawName)
        {
            if (string.IsNullOrWhiteSpace(rawName)) return string.Empty;
            string trimmed = rawName.Trim();
            int cloneIdx = trimmed.IndexOf("(Clone)", StringComparison.Ordinal);
            if (cloneIdx >= 0)
            {
                trimmed = trimmed.Substring(0, cloneIdx).Trim();
            }
            return trimmed;
        }

        public void SaveSalesLogToDisk()
        {
            EnsureInitialized();
            try
            {
                int dayNum = uiController != null ? Mathf.Max(1, uiController.CurrentDayNumber) : 1;
                ledger.SaveSalesLogToFile(SalesLogFilePath, dayNum);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[StoreInventoryManager] 판매 로그 파일 저장 실패: " + ex.Message);
            }
        }

        public string BuildSettlementDetailText(int maxLines = int.MaxValue)
        {
            EnsureInitialized();
            SaveSalesLogToDisk();
            if (StoreInventoryLedger.TryLoadSalesLogSummaryFromFile(SalesLogFilePath, out string loadedReport) &&
                !string.IsNullOrWhiteSpace(loadedReport))
            {
                return loadedReport;
            }

            return ledger.BuildReceiptDetailReport(maxLines);
        }

        private void ApplyInitialStockSeeds()
        {
            if (initialStockSeeds == null || initialStockSeeds.Count == 0) return;

            for (int i = 0; i < initialStockSeeds.Count; i++)
            {
                StockSeedEntry entry = initialStockSeeds[i];
                if (!string.IsNullOrWhiteSpace(entry.itemId))
                {
                    ledger.SetInitialStock(entry.itemId, entry.initialStock);
                }
            }
        }

        private void SyncInspectorMirror()
        {
            if (ledger == null) return;
            todayUnitsSold = ledger.TodayUnitsSold;
            todayRevenueWon = ledger.TodayRevenueWon;
            cumulativeRevenueWon = ledger.CumulativeRevenueWon;
            totalRemainingStock = ledger.TotalCurrentStock;

            liveItemsSnapshot.Clear();
            IReadOnlyList<StoreItemRecord> all = ledger.Items;
            for (int i = 0; i < all.Count; i++)
            {
                liveItemsSnapshot.Add(all[i]);
            }
        }

        public bool TryGetRestockPlacement(StoreItemCategory category, Vector3 aislePosition, out NpcStockPlacement placement)
        {
            placement = default;
            if (!isShelfVisualsIndexed) IndexSceneShelfVisuals(false);
            if (!shelfVisualsByCategory.TryGetValue(category, out List<GameObject> products)) return false;

            float bestScore = float.PositiveInfinity;
            foreach (GameObject product in products)
            {
                MeshRenderer visual = product != null ? product.GetComponentInChildren<MeshRenderer>(true) : null;
                if (visual == null ||
                    !visual.TryGetComponent(out MeshFilter mesh) || mesh.sharedMesh == null)
                    continue;

                Bounds bounds = visual.bounds;
                float height = bounds.center.y - aislePosition.y;
                if (height < 0.42f || height > 1.65f) continue;
                Vector3 toAisle = Vector3.ProjectOnPlane(aislePosition - bounds.center, Vector3.up);
                if (toAisle.sqrMagnitude > 4.5f * 4.5f) continue;

                float productScore = toAisle.magnitude + Mathf.Abs(height - 1.15f) * 2.4f;
                if (productScore >= bestScore) continue;

                if (toAisle.sqrMagnitude > 0.01f)
                    ScoreShelfApproach(visual, bounds, aislePosition, toAisle.normalized, productScore,
                        ref bestScore, ref placement);
                foreach (Vector3 direction in ShelfApproachDirections)
                    ScoreShelfApproach(visual, bounds, aislePosition, direction, productScore,
                        ref bestScore, ref placement);
            }
            return placement.Product != null;
        }

        private static void ScoreShelfApproach(MeshRenderer visual, Bounds bounds, Vector3 aislePosition,
            Vector3 outward, float productScore, ref float bestScore, ref NpcStockPlacement placement)
        {
            float frontExtent = Mathf.Abs(outward.x) * bounds.extents.x + Mathf.Abs(outward.z) * bounds.extents.z;
            Vector3 contact = bounds.center + outward * (frontExtent + 0.055f);
            foreach (float distance in ShelfStandDistances)
            {
                Vector3 stand = contact + outward * distance;
                stand.y = aislePosition.y;
                if (!NavMesh.SamplePosition(stand, out NavMeshHit navPoint, 0.55f, NavMesh.AllAreas) ||
                    Mathf.Abs(navPoint.position.y - aislePosition.y) > 0.4f)
                    continue;

                Vector3 reach = Vector3.ProjectOnPlane(contact - navPoint.position, Vector3.up);
                float reachDistance = reach.magnitude;
                if (reachDistance > 0.77f || Vector3.Dot(reach, -outward) < 0.26f)
                    continue;

                float aisleDistance = Vector3.ProjectOnPlane(navPoint.position - aislePosition, Vector3.up).magnitude;
                float score = productScore + aisleDistance * 0.3f + Mathf.Abs(reachDistance - 0.48f) * 2f;
                if (score >= bestScore)
                    continue;

                placement = new NpcStockPlacement(visual, navPoint.position, contact, Quaternion.LookRotation(reach));
                bestScore = score;
            }
        }
    }

    public enum FloorSpillLiquidType
    {
        DirtyWater = 0,
        SpilledCoffee = 1,
        MuddyWater = 2,
        GreenLiquid = 3,
        RedLiquid = 4
    }

    public sealed class FloorSpillMarker : MonoBehaviour
    {
        public int SpillId { get; internal set; }
    }

    /// <summary>
    /// 스플래터 SDF 아틀라스 셰이더(URP_DirtyWaterSpill)의 인스턴스별 형태(4종+좌우반전), 색상, 번짐 애니메이션을 제어한다.
    /// </summary>
    public sealed class FloorSpillVisualAnimator : MonoBehaviour
    {
        private static readonly int VariantIndexId = Shader.PropertyToID("_VariantIndex");
        private static readonly int MirrorFlipId = Shader.PropertyToID("_MirrorFlip");
        private static readonly int SeedId = Shader.PropertyToID("_Seed");
        private static readonly int SpreadId = Shader.PropertyToID("_SpreadProgress");
        private static readonly int CleanId = Shader.PropertyToID("_CleanProgress");
        private static readonly int MainColorId = Shader.PropertyToID("_MainColor");
        private static readonly int DeepColorId = Shader.PropertyToID("_DeepColor");
        private static readonly int EdgeColorId = Shader.PropertyToID("_EdgeColor");
        private static readonly int ScumColorId = Shader.PropertyToID("_ScumColor");

        private MeshRenderer targetRenderer;
        private MaterialPropertyBlock mpb;
        private FloorSpillLiquidType liquidType;
        private int variantIndex;
        private float mirrorFlip = 1f;
        private float randomSeed = 1f;
        private float spreadProgress = 1f;
        private float spreadDuration = 0.48f;
        private float cleanProgress;
        private bool isSpreading;

        public void Initialize(
            MeshRenderer renderer,
            FloorSpillLiquidType type,
            int variant,
            bool mirrorHorizontal,
            float seed,
            bool animateSpread = true,
            float durationSeconds = 0.48f)
        {
            targetRenderer = renderer;
            liquidType = type;
            variantIndex = Mathf.Abs(variant) % 4;
            mirrorFlip = mirrorHorizontal ? -1f : 1f;
            randomSeed = seed;
            spreadDuration = Mathf.Max(0.08f, durationSeconds);
            cleanProgress = 0f;
            spreadProgress = animateSpread ? 0.06f : 1f;
            isSpreading = animateSpread;
            ApplyProperties();
        }

        public void SetCleanProgress(float progress01)
        {
            float clamped = Mathf.Clamp01(progress01);
            if (Mathf.Abs(cleanProgress - clamped) <= 0.0005f) return;
            cleanProgress = clamped;
            ApplyProperties();
        }

        private void Update()
        {
            if (!isSpreading) return;

            spreadProgress += Time.deltaTime / spreadDuration;
            if (spreadProgress >= 1f)
            {
                spreadProgress = 1f;
                isSpreading = false;
            }
            ApplyProperties();
        }

        private void ApplyProperties()
        {
            if (targetRenderer == null) targetRenderer = GetComponentInChildren<MeshRenderer>();
            if (targetRenderer == null) return;
            if (mpb == null) mpb = new MaterialPropertyBlock();

            targetRenderer.GetPropertyBlock(mpb);
            mpb.SetFloat(VariantIndexId, variantIndex);
            mpb.SetFloat(MirrorFlipId, mirrorFlip);
            mpb.SetFloat(SeedId, randomSeed);
            mpb.SetFloat(SpreadId, spreadProgress);
            mpb.SetFloat(CleanId, cleanProgress);

            switch (liquidType)
            {
                case FloorSpillLiquidType.DirtyWater:
                    // 레퍼런스 스플래터 느낌의 짙은 슬레이트/오염수 톤 + 젖은 광택
                    mpb.SetColor(MainColorId, new Color(0.18f, 0.25f, 0.27f, 0.74f));
                    mpb.SetColor(DeepColorId, new Color(0.10f, 0.15f, 0.17f, 0.88f));
                    mpb.SetColor(EdgeColorId, new Color(0.07f, 0.11f, 0.13f, 0.92f));
                    mpb.SetColor(ScumColorId, new Color(0.92f, 0.97f, 1.00f, 1.00f));
                    break;

                case FloorSpillLiquidType.SpilledCoffee:
                    mpb.SetColor(MainColorId, new Color(0.24f, 0.13f, 0.06f, 0.78f));
                    mpb.SetColor(DeepColorId, new Color(0.11f, 0.05f, 0.02f, 0.90f));
                    mpb.SetColor(EdgeColorId, new Color(0.08f, 0.04f, 0.015f, 0.94f));
                    mpb.SetColor(ScumColorId, new Color(0.95f, 0.88f, 0.80f, 1.00f));
                    break;

                case FloorSpillLiquidType.MuddyWater:
                    mpb.SetColor(MainColorId, new Color(0.32f, 0.25f, 0.16f, 0.74f));
                    mpb.SetColor(DeepColorId, new Color(0.18f, 0.13f, 0.08f, 0.88f));
                    mpb.SetColor(EdgeColorId, new Color(0.13f, 0.09f, 0.05f, 0.92f));
                    mpb.SetColor(ScumColorId, new Color(0.93f, 0.90f, 0.85f, 1.00f));
                    break;

                case FloorSpillLiquidType.GreenLiquid:
                    mpb.SetColor(MainColorId, new Color(0.12f, 0.56f, 0.24f, 0.70f));
                    mpb.SetColor(DeepColorId, new Color(0.06f, 0.34f, 0.13f, 0.84f));
                    mpb.SetColor(EdgeColorId, new Color(0.04f, 0.24f, 0.09f, 0.90f));
                    mpb.SetColor(ScumColorId, new Color(0.88f, 1.00f, 0.90f, 1.00f));
                    break;

                case FloorSpillLiquidType.RedLiquid:
                    mpb.SetColor(MainColorId, new Color(0.66f, 0.11f, 0.13f, 0.72f));
                    mpb.SetColor(DeepColorId, new Color(0.38f, 0.04f, 0.05f, 0.86f));
                    mpb.SetColor(EdgeColorId, new Color(0.26f, 0.03f, 0.04f, 0.92f));
                    mpb.SetColor(ScumColorId, new Color(1.00f, 0.90f, 0.90f, 1.00f));
                    break;
            }

            targetRenderer.SetPropertyBlock(mpb);
        }
    }

    /// <summary>
    /// 바닥 오염 지대 공중에 남은 시간(패널티 카운트다운)과 실시간 닦기 진행률을 표시하는 월드 스페이스 빌보드 라벨.
    /// </summary>
    public sealed class FloorSpillWorldLabel : MonoBehaviour
    {
        private static readonly Color NormalBgColor = new Color(0.11f, 0.14f, 0.20f, 0.90f);
        private static readonly Color UrgentBgColor = new Color(0.56f, 0.25f, 0.08f, 0.93f);
        private static readonly Color PenaltyBgColor = new Color(0.60f, 0.11f, 0.13f, 0.95f);
        private static readonly Color PlayerCleanBgColor = new Color(0.08f, 0.40f, 0.32f, 0.94f);
        private static readonly Color EmployeeCleanBgColor = new Color(0.10f, 0.30f, 0.46f, 0.94f);

        private StoreUiSessionController uiController;
        private Canvas worldCanvas;
        private Image badgeBg;
        private Text labelText;
        private GameObject progressBarRoot;
        private RectTransform progressFillRt;
        private float baseHeight = 0.62f;
        private float bobPhase;

        public static FloorSpillWorldLabel Create(Transform spillRoot, StoreUiSessionController ui, Font font, float heightMeters = 0.62f)
        {
            GameObject labelObj = new GameObject("SpillFloatingTimerLabel", typeof(RectTransform));
            labelObj.transform.SetParent(spillRoot, false);
            labelObj.transform.localPosition = new Vector3(0f, heightMeters, 0f);
            labelObj.transform.localScale = Vector3.one * 0.0023f;

            Canvas canvas = labelObj.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingOrder = 45;

            RectTransform canvasRt = labelObj.GetComponent<RectTransform>();
            canvasRt.sizeDelta = new Vector2(310f, 72f);

            GameObject bgObj = new GameObject("BadgeBg", typeof(RectTransform), typeof(Image));
            bgObj.transform.SetParent(labelObj.transform, false);
            RectTransform bgRt = bgObj.GetComponent<RectTransform>();
            bgRt.anchorMin = Vector2.zero;
            bgRt.anchorMax = Vector2.one;
            bgRt.offsetMin = Vector2.zero;
            bgRt.offsetMax = Vector2.zero;

            Image bgImg = bgObj.GetComponent<Image>();
            bgImg.color = NormalBgColor;
            bgImg.raycastTarget = false;

            GameObject txtObj = new GameObject("LabelText", typeof(RectTransform), typeof(Text));
            txtObj.transform.SetParent(bgObj.transform, false);
            RectTransform txtRt = txtObj.GetComponent<RectTransform>();
            txtRt.anchorMin = new Vector2(0f, 0.22f);
            txtRt.anchorMax = new Vector2(1f, 1f);
            txtRt.offsetMin = new Vector2(12f, 0f);
            txtRt.offsetMax = new Vector2(-12f, -4f);

            Text txt = txtObj.GetComponent<Text>();
            txt.font = font != null ? font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            txt.fontSize = 27;
            txt.fontStyle = FontStyle.Bold;
            txt.alignment = TextAnchor.MiddleCenter;
            txt.color = new Color(1f, 0.96f, 0.86f, 1f);
            txt.horizontalOverflow = HorizontalWrapMode.Overflow;
            txt.verticalOverflow = VerticalWrapMode.Overflow;
            txt.raycastTarget = false;

            GameObject barRoot = new GameObject("CleanProgressTrack", typeof(RectTransform), typeof(Image));
            barRoot.transform.SetParent(bgObj.transform, false);
            RectTransform barRt = barRoot.GetComponent<RectTransform>();
            barRt.anchorMin = new Vector2(0.08f, 0.08f);
            barRt.anchorMax = new Vector2(0.92f, 0.22f);
            barRt.offsetMin = Vector2.zero;
            barRt.offsetMax = Vector2.zero;

            Image trackImg = barRoot.GetComponent<Image>();
            trackImg.color = new Color(0.04f, 0.06f, 0.09f, 0.82f);
            trackImg.raycastTarget = false;

            GameObject fillObj = new GameObject("CleanProgressFill", typeof(RectTransform), typeof(Image));
            fillObj.transform.SetParent(barRoot.transform, false);
            RectTransform fillRt = fillObj.GetComponent<RectTransform>();
            fillRt.anchorMin = Vector2.zero;
            fillRt.anchorMax = new Vector2(0f, 1f);
            fillRt.offsetMin = Vector2.zero;
            fillRt.offsetMax = Vector2.zero;

            Image fillImg = fillObj.GetComponent<Image>();
            fillImg.color = new Color(0.32f, 0.96f, 0.78f, 1f);
            fillImg.raycastTarget = false;
            barRoot.SetActive(false);

            UiCrispTypographyUtility.ApplyToHierarchy(labelObj);

            FloorSpillWorldLabel comp = labelObj.AddComponent<FloorSpillWorldLabel>();
            comp.uiController = ui;
            comp.worldCanvas = canvas;
            comp.badgeBg = bgImg;
            comp.labelText = txt;
            comp.progressBarRoot = barRoot;
            comp.progressFillRt = fillRt;
            comp.baseHeight = heightMeters;
            comp.bobPhase = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
            return comp;
        }

        public void RenderState(
            float remainSeconds,
            bool isPenaltyPhase,
            float cleanProgress01,
            bool isPlayerCleaning,
            bool isEmployeeCleaning)
        {
            if (labelText == null || badgeBg == null) return;

            int sec = Mathf.Max(0, Mathf.CeilToInt(remainSeconds));
            int pct = Mathf.Clamp(Mathf.RoundToInt(cleanProgress01 * 100f), 0, 100);
            bool showBar = isPlayerCleaning || isEmployeeCleaning || cleanProgress01 > 0.01f;

            if (isPlayerCleaning)
            {
                badgeBg.color = PlayerCleanBgColor;
                labelText.color = new Color(0.86f, 1f, 0.95f, 1f);
                labelText.text = $"닦는 중... {pct}%";
            }
            else if (isEmployeeCleaning)
            {
                badgeBg.color = EmployeeCleanBgColor;
                labelText.color = new Color(0.86f, 0.96f, 1f, 1f);
                labelText.text = $"알바 청소 중... {pct}%";
            }
            else if (isPenaltyPhase)
            {
                badgeBg.color = PenaltyBgColor;
                labelText.color = new Color(1f, 0.94f, 0.82f, 1f);
                labelText.text = cleanProgress01 > 0.01f
                    ? $"매출 차감 중! · {sec}초 ({pct}%)"
                    : $"매출 차감 중! · {sec}초";
            }
            else
            {
                bool urgent = remainSeconds <= 5f;
                badgeBg.color = urgent ? UrgentBgColor : NormalBgColor;
                labelText.color = urgent
                    ? new Color(1f, 0.92f, 0.72f, 1f)
                    : new Color(1f, 0.96f, 0.86f, 1f);
                labelText.text = cleanProgress01 > 0.01f
                    ? $"오염 · {sec}초 ({pct}%)"
                    : $"오염 · 남은 시간 {sec}초";
            }

            if (progressBarRoot != null)
            {
                if (progressBarRoot.activeSelf != showBar)
                {
                    progressBarRoot.SetActive(showBar);
                }
                if (showBar && progressFillRt != null)
                {
                    progressFillRt.anchorMax = new Vector2(Mathf.Clamp01(cleanProgress01), 1f);
                }
            }
        }

        private void LateUpdate()
        {
            if (worldCanvas != null)
            {
                bool visible = uiController == null ||
                    (uiController.CurrentMode == UiScreenMode.InGame &&
                     !uiController.IsPauseMenuOpen &&
                     !uiController.IsSettingsOpen &&
                     !uiController.IsTransitionFading);
                if (worldCanvas.enabled != visible)
                {
                    worldCanvas.enabled = visible;
                }
                if (!visible) return;
            }

            float bobY = baseHeight + Mathf.Sin(Time.time * 2.5f + bobPhase) * 0.025f;
            transform.localPosition = new Vector3(0f, bobY, 0f);

            Camera cam = Camera.main;
            if (cam != null)
            {
                transform.rotation = cam.transform.rotation;
            }
        }
    }

    /// <summary>
    /// 2일차부터 손님이 매장에 입장할 때 일정 확률로 바닥 오염을 생성하고,
    /// 유예 시간 내 청소([E] 직접 청소 또는 직원 '청소해' 명령)하지 않으면 매출 패널티를 부과한다.
    /// 추후 매장 별점·평판 시스템과 연동할 수 있도록 이벤트를 제공한다.
    /// </summary>
    public sealed class StoreCleanlinessEventController : MonoBehaviour
    {
        private sealed class ActiveSpill
        {
            public int Id;
            public Vector3 Position;
            public GameObject Root;
            public FloorSpillVisualAnimator VisualAnimator;
            public FloorSpillWorldLabel WorldLabel;
            public float AgeSeconds;
            public float NextPenaltyAt;
            public float CleanProgress01;
            public bool IsBeingCleanedByPlayer;
            public bool IsBeingCleanedByEmployee;
        }

        private sealed class PendingSpillDrop
        {
            public Transform Customer;
            public float RemainingSeconds;
        }

        [Header("Day 2+ Floor Spill / Cleaning Event")]
        [SerializeField, Min(1)] private int minEventDay = 2;
        [SerializeField, Range(0f, 1f)] private float spillChancePerCustomerEntry = 0.28f;
        [SerializeField, Min(1)] private int maxActiveSpills = 2;
        [SerializeField, Min(5f)] private float minSpillSpawnCooldownSeconds = 18f;
        [SerializeField, Min(3f)] private float graceSecondsBeforePenalty = 15f;
        [SerializeField, Min(3f)] private float penaltyIntervalSeconds = 10f;
        [SerializeField, Min(1f)] private float cleanlinessReputationPenaltyPerTick = 6f;
        [SerializeField] private float playerCleanInteractDistance = 2.6f;
        [SerializeField, Range(2.0f, 3.0f)] private float playerCleanHoldSeconds = 2.5f;
        [Tooltip("Optional custom 3D spill/decal prefab. Leave empty to use built-in glossy liquid splatter visual.")]
        [SerializeField] private GameObject customSpillPrefab;

        private const float InitialSpillCooldownSeconds = 8f;
        private const float FloorFlushOffsetMeters = 0.0020f;
        private const float SpillLayerStepMeters = 0.00018f;

        private static readonly Vector3[] OpenAisleFallbackAnchors =
        {
            new Vector3(0.0f, 0f, -1.65f),
            new Vector3(-1.65f, 0f, -1.65f),
            new Vector3(1.85f, 0f, -1.65f),
            new Vector3(3.45f, 0f, 1.35f),
            new Vector3(-0.20f, 0f, 1.25f),
            new Vector3(-2.30f, 0f, 1.25f),
            new Vector3(1.90f, 0f, 1.25f),
            new Vector3(0.20f, 0f, 2.75f),
            new Vector3(-2.20f, 0f, 2.75f),
            new Vector3(2.40f, 0f, 2.75f)
        };

        private StoreInventoryManager inventoryManager;
        private StoreUiSessionController uiController;
        private NpcPopulationController npcPopulation;
        private Transform spillsContainer;
        private Transform entranceAnchor;
        private Material sharedSpillMaterial;
        private bool ownsSpillMaterialInstance;
        private Mesh cachedQuadMesh;
        private Font cachedLabelFont;
        private bool hasCachedFloorTopY;
        private float cachedFloorTopY;

        private int playerCleaningSpillId = -1;
        private int employeeCleaningSpillId = -1;
        private bool employeeSweepAudioRequested;
        private GameObject firstPersonWipeToolObj;
        private Transform firstPersonWipeAttachedCam;
        private float firstPersonWipePhase;
        private readonly List<Material> transientWipeMaterials = new List<Material>();

        private readonly List<ActiveSpill> activeSpills = new List<ActiveSpill>();
        private readonly List<PendingSpillDrop> pendingDrops = new List<PendingSpillDrop>();
        private readonly HashSet<Transform> evaluatedCustomers = new HashSet<Transform>();
        private int nextSpillId = 1;
        private float nextCustomerScanTime;
        private float spillSpawnCooldownRemaining;
        private float pressureTimeScale = 1.0f;
        private float pressurePenaltyMultiplier = 1.0f;

        public event Action<int, int> CleanlinessPenaltyTriggered;
        public event Action<int> SpillCountChanged;

        public int ActiveSpillCount => activeSpills.Count;

        public void SetPressureModifier(float timeScale, float penaltyMultiplier)
        {
            pressureTimeScale = Mathf.Clamp(timeScale, 0.35f, 1.5f);
            pressurePenaltyMultiplier = Mathf.Clamp(penaltyMultiplier, 0.5f, 3.0f);
        }

        public void DebugSpawnSpillNow()
        {
            Vector3 pos = ResolveSpillSpawnPosition(null);
            SpawnSpillAt(pos);
        }

        public void SpawnSpillAtWorldPosition(Vector3 worldPos)
        {
            float desiredDiameter = UnityEngine.Random.Range(1.04f, 1.30f);
            Vector3 clearPos = ResolveClearSpillPosition(worldPos, desiredDiameter, out float fittedDiameter);
            SpawnSpillAt(clearPos, fittedDiameter);
        }

        public Vector3 ResolveClearSpillPosition(Vector3 desiredWorldPos, float desiredDiameter, out float fittedDiameter)
        {
            float floorY = ResolveExactFloorSurfaceY(desiredWorldPos);
            Vector3 clamped = new Vector3(
                Mathf.Clamp(desiredWorldPos.x, -4.8f, 4.6f),
                floorY,
                Mathf.Clamp(desiredWorldPos.z, -2.5f, 3.2f));

            // 1차: 희망 크기로 주변 동심원 탐색
            float[] diametersToTry =
            {
                Mathf.Clamp(desiredDiameter, 0.96f, 1.32f),
                0.88f
            };
            float[] searchRadii = { 0f, 0.35f, 0.70f, 1.05f, 1.45f, 1.85f };

            for (int d = 0; d < diametersToTry.Length; d++)
            {
                float candidateDiam = diametersToTry[d];
                float obstacleRadius = candidateDiam * 0.44f + 0.08f;
                for (int rIdx = 0; rIdx < searchRadii.Length; rIdx++)
                {
                    float ring = searchRadii[rIdx];
                    int steps = ring < 0.01f ? 1 : 12;
                    for (int s = 0; s < steps; s++)
                    {
                        float angle = (s / (float)steps) * Mathf.PI * 2f;
                        Vector3 probe = clamped + new Vector3(Mathf.Cos(angle) * ring, 0f, Mathf.Sin(angle) * ring);
                        if (TryValidateClearSpillSpot(probe, floorY, obstacleRadius, out Vector3 validated))
                        {
                            fittedDiameter = candidateDiam;
                            return validated;
                        }
                    }
                }
            }

            // 2차: 검증된 넓은 통로 앵커 중 가장 가까운 비어 있는 위치 선택
            float bestSqr = float.MaxValue;
            Vector3 bestAnchor = clamped;
            bool foundAnchor = false;
            for (int i = 0; i < OpenAisleFallbackAnchors.Length; i++)
            {
                Vector3 anchor = OpenAisleFallbackAnchors[i];
                anchor.y = floorY;
                if (!TryValidateClearSpillSpot(anchor, floorY, 0.50f, out Vector3 validated)) continue;
                float sqr = (validated - clamped).sqrMagnitude;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    bestAnchor = validated;
                    foundAnchor = true;
                }
            }

            if (foundAnchor)
            {
                fittedDiameter = Mathf.Min(desiredDiameter, 1.06f);
                return bestAnchor;
            }

            fittedDiameter = 0.88f;
            return NavMesh.SamplePosition(clamped, out NavMeshHit fallbackHit, 2.0f, NavMesh.AllAreas)
                ? new Vector3(fallbackHit.position.x, floorY, fallbackHit.position.z)
                : clamped;
        }

        private bool TryValidateClearSpillSpot(Vector3 candidate, float floorY, float obstacleRadius, out Vector3 resolved)
        {
            resolved = candidate;
            if (candidate.x < -5.0f || candidate.x > 4.9f || candidate.z < -2.7f || candidate.z > 3.35f)
            {
                return false;
            }

            if (!NavMesh.SamplePosition(new Vector3(candidate.x, floorY, candidate.z), out NavMeshHit navHit, 0.40f, NavMesh.AllAreas))
            {
                return false;
            }

            Vector2 drift = new Vector2(navHit.position.x - candidate.x, navHit.position.z - candidate.z);
            if (drift.sqrMagnitude > 0.09f)
            {
                return false;
            }

            Vector3 navPoint = navHit.position;
            // NavMesh 경계(매대/벽/카운터 모서리)로부터 최소 여유 확보
            if (NavMesh.FindClosestEdge(navPoint, out NavMeshHit edgeHit, NavMesh.AllAreas) &&
                edgeHit.distance < Mathf.Max(0.24f, obstacleRadius * 0.45f))
            {
                return false;
            }

            // 주변 8방향 외곽 지점이 모두 장애물 없이 보행 가능한지 확인
            float rimProbe = obstacleRadius * 0.85f;
            for (int i = 0; i < 8; i++)
            {
                float a = i * (Mathf.PI * 0.25f);
                Vector3 edgePt = navPoint + new Vector3(Mathf.Cos(a) * rimProbe, 0f, Mathf.Sin(a) * rimProbe);
                if (NavMesh.Raycast(navPoint, edgePt, out _, NavMesh.AllAreas))
                {
                    return false;
                }
            }

            // 실제 3D 콜라이더(매대, 냉장고, 계산대, 시식 테이블, 의자, 벽 등)와 겹치는지 검사
            Vector3 checkCenter = new Vector3(navPoint.x, floorY, navPoint.z);
            if (HasBlockingPropOverlap(checkCenter, floorY, obstacleRadius))
            {
                return false;
            }

            if (IsTooCloseToExistingSpill(checkCenter))
            {
                return false;
            }

            resolved = checkCenter;
            return true;
        }

        private static bool HasBlockingPropOverlap(Vector3 center, float floorY, float radius)
        {
            Vector3 p0 = new Vector3(center.x, floorY + 0.10f, center.z);
            Vector3 p1 = new Vector3(center.x, floorY + 1.55f, center.z);
            Collider[] overlaps = Physics.OverlapCapsule(p0, p1, radius, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < overlaps.Length; i++)
            {
                Collider col = overlaps[i];
                if (col == null || !col.enabled || col.isTrigger) continue;
                if (IsIgnorableSpillOverlapCollider(col)) continue;
                return true;
            }
            return false;
        }

        private static bool IsIgnorableSpillOverlapCollider(Collider col)
        {
            if (col is CharacterController) return true;
            if (col.GetComponentInParent<NavMeshAgent>() != null) return true;
            if (col.GetComponentInParent<FloorSpillMarker>() != null) return true;

            Transform tr = col.transform;
            while (tr != null)
            {
                string n = tr.name;
                if (n.IndexOf("Floor", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Tile", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Ground", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Ceiling", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Roof", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Player", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Employee", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.StartsWith("손님 ", StringComparison.Ordinal) ||
                    n.StartsWith("Demo_", StringComparison.Ordinal))
                {
                    return true;
                }
                tr = tr.parent;
            }

            return false;
        }

        public void Initialize(
            StoreInventoryManager manager,
            StoreUiSessionController ui,
            NpcPopulationController population)
        {
            if (manager != null) inventoryManager = manager;
            if (ui != null) uiController = ui;
            if (population != null && npcPopulation != population)
            {
                npcPopulation = population;
                entranceAnchor = npcPopulation.transform.Find("Customer_Entrance");
            }
        }

        public void ResetForDay(int dayNumber)
        {
            StopAllCleaningAudioAndVisuals();

            for (int i = 0; i < activeSpills.Count; i++)
            {
                if (activeSpills[i].Root != null)
                {
                    Destroy(activeSpills[i].Root);
                }
            }

            activeSpills.Clear();
            pendingDrops.Clear();
            evaluatedCustomers.Clear();
            nextCustomerScanTime = 0f;
            spillSpawnCooldownRemaining = InitialSpillCooldownSeconds;
            hasCachedFloorTopY = false;
            SpillCountChanged?.Invoke(0);
        }

        private void OnDisable()
        {
            StopAllCleaningAudioAndVisuals();
        }

        private void OnDestroy()
        {
            StopAllCleaningAudioAndVisuals();
            if (firstPersonWipeToolObj != null)
            {
                Destroy(firstPersonWipeToolObj);
                firstPersonWipeToolObj = null;
            }
            for (int i = 0; i < transientWipeMaterials.Count; i++)
            {
                if (transientWipeMaterials[i] != null) Destroy(transientWipeMaterials[i]);
            }
            transientWipeMaterials.Clear();
            if (ownsSpillMaterialInstance && sharedSpillMaterial != null)
            {
                Destroy(sharedSpillMaterial);
            }
            sharedSpillMaterial = null;
            ownsSpillMaterialInstance = false;
        }

        private void Update()
        {
            if (uiController == null) uiController = FindAnyObjectByType<StoreUiSessionController>();
            if (inventoryManager == null) inventoryManager = GetComponent<StoreInventoryManager>();
            if (npcPopulation == null)
            {
                npcPopulation = FindAnyObjectByType<NpcPopulationController>();
                if (npcPopulation != null) entranceAnchor = npcPopulation.transform.Find("Customer_Entrance");
            }

            if (uiController == null || inventoryManager == null) return;
            if (uiController.CurrentMode != UiScreenMode.InGame ||
                uiController.IsPauseMenuOpen ||
                uiController.IsSettingsOpen ||
                uiController.IsTransitionFading ||
                StoreStartupLoadingWarmup.IsWarmingUp)
            {
                StopAllCleaningAudioAndVisuals();
                return;
            }

            float dt = Time.deltaTime;
            TickSpillSpawnCooldown(dt);

            int dayNumber = Mathf.Max(1, uiController.CurrentDayNumber);
            if (dayNumber >= minEventDay && Time.unscaledTime >= nextCustomerScanTime)
            {
                nextCustomerScanTime = Time.unscaledTime + 0.35f;
                ScanEnteringCustomersForSpills();
            }

            TickPendingSpillDrops(dt);
            TickActiveSpillPenalties(dt);
            SyncSweepLoopAudio();
        }

        private void TickSpillSpawnCooldown(float dt)
        {
            spillSpawnCooldownRemaining = Mathf.Max(0f, spillSpawnCooldownRemaining - dt / pressureTimeScale);
        }

        private void ScanEnteringCustomersForSpills()
        {
            // Keep customers eligible until there is room and they can actually roll for a spill.
            if (npcPopulation == null || spillSpawnCooldownRemaining > 0f ||
                activeSpills.Count + pendingDrops.Count >= Mathf.Min(maxActiveSpills, 2)) return;

            Transform npcRoot = npcPopulation.transform;
            if (entranceAnchor == null)
            {
                entranceAnchor = npcRoot.Find("Customer_Entrance");
            }

            float chance = Mathf.Clamp01(spillChancePerCustomerEntry);
            int childCount = npcRoot.childCount;
            for (int i = 0; i < childCount; i++)
            {
                Transform child = npcRoot.GetChild(i);
                if (child == null || !child.gameObject.activeInHierarchy) continue;
                if (!child.name.StartsWith("손님 ", StringComparison.Ordinal)) continue;
                if (evaluatedCustomers.Contains(child)) continue;

                Vector3 pos = child.position;
                bool enteredStore = entranceAnchor == null
                    ? (pos.x > -6.8f && pos.x < 6.4f && pos.z < 3.8f)
                    : (Vector3.Distance(pos, entranceAnchor.position) <= 1.8f ||
                       (pos.z < entranceAnchor.position.z - 0.1f && pos.x > -6.8f && pos.x < 6.4f));
                if (!enteredStore) continue;

                evaluatedCustomers.Add(child);
                if (chance > 0f && UnityEngine.Random.value <= chance)
                {
                    spillSpawnCooldownRemaining = Mathf.Max(14f, minSpillSpawnCooldownSeconds);
                    pendingDrops.Add(new PendingSpillDrop
                    {
                        Customer = child,
                        RemainingSeconds = UnityEngine.Random.Range(0.9f, 2.3f)
                    });
                    break;
                }
            }
        }

        private void TickPendingSpillDrops(float dt)
        {
            for (int i = pendingDrops.Count - 1; i >= 0; i--)
            {
                PendingSpillDrop drop = pendingDrops[i];
                drop.RemainingSeconds -= dt;
                if (drop.RemainingSeconds > 0f) continue;

                pendingDrops.RemoveAt(i);
                if (activeSpills.Count >= Mathf.Min(maxActiveSpills, 2)) continue;

                Vector3 candidatePos = ResolveSpillSpawnPosition(drop.Customer);
                SpawnSpillAt(candidatePos);
            }
        }

        private Vector3 ResolveSpillSpawnPosition(Transform customer)
        {
            Vector3 desired = customer != null && customer.gameObject.activeInHierarchy
                ? customer.position
                : new Vector3(
                    UnityEngine.Random.Range(-2.6f, 3.8f),
                    0f,
                    UnityEngine.Random.Range(-0.2f, 2.8f));

            desired.y = 0f;

            // 매장 내부 통로 영역으로 살짝 보정해 문 밖 보도에 생성되지 않게 한다.
            if (desired.z > 3.4f || desired.x > 5.0f || desired.x < -5.0f)
            {
                desired = new Vector3(
                    Mathf.Clamp(desired.x, -4.4f, 4.4f),
                    0f,
                    UnityEngine.Random.Range(0.2f, 2.8f));
            }

            return ResolveClearSpillPosition(desired, 1.16f, out _);
        }

        private bool IsTooCloseToExistingSpill(Vector3 point)
        {
            for (int i = 0; i < activeSpills.Count; i++)
            {
                Vector3 diff = activeSpills[i].Position - point;
                diff.y = 0f;
                if (diff.sqrMagnitude < 1.82f)
                {
                    return true;
                }
            }
            return false;
        }

        private void SpawnSpillAt(Vector3 position, float overrideDiameter = -1f)
        {
            EnsureSpillContainerAndMaterials();

            int id = nextSpillId++;
            float desiredDiameter = overrideDiameter > 0.2f
                ? overrideDiameter
                : UnityEngine.Random.Range(1.04f, 1.30f);
            Vector3 safePos = ResolveClearSpillPosition(position, desiredDiameter, out float fittedDiameter);

            // NavMesh.SamplePosition이 반환하는 공중 오프셋 대신 실제 매장 바닥 표면에 2mm 밀착 배치한다.
            float exactFloorY = ResolveExactFloorSurfaceY(safePos);
            Vector3 flushPosition = new Vector3(
                safePos.x,
                exactFloorY + FloorFlushOffsetMeters + (id % 16) * SpillLayerStepMeters,
                safePos.z);

            GameObject root;
            FloorSpillVisualAnimator visualAnimator = null;
            if (customSpillPrefab != null)
            {
                root = Instantiate(customSpillPrefab, flushPosition, Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f), spillsContainer);
                root.name = $"FloorSpill_{id}";
                BoxCollider col = root.GetComponent<BoxCollider>();
                if (col == null)
                {
                    col = root.AddComponent<BoxCollider>();
                    col.size = new Vector3(1.15f, 0.14f, 1.15f);
                    col.center = new Vector3(0f, 0.07f, 0f);
                }
                col.isTrigger = true;
                visualAnimator = root.GetComponent<FloorSpillVisualAnimator>();
            }
            else
            {
                root = BuildSplatterSpillVisual(id, flushPosition, fittedDiameter, out visualAnimator);
            }

            FloorSpillMarker marker = root.GetComponent<FloorSpillMarker>();
            if (marker == null)
            {
                marker = root.AddComponent<FloorSpillMarker>();
            }
            marker.SpillId = id;

            // 오염 지대 바로 공중에 남은 시간 / 청소 진행률을 띄우는 월드 라벨 부착
            FloorSpillWorldLabel worldLabel = FloorSpillWorldLabel.Create(root.transform, uiController, ResolveLabelFont(), 0.62f);

            float effectiveGrace = Mathf.Max(4f, graceSecondsBeforePenalty * pressureTimeScale);
            ActiveSpill spill = new ActiveSpill
            {
                Id = id,
                Position = flushPosition,
                Root = root,
                VisualAnimator = visualAnimator,
                WorldLabel = worldLabel,
                AgeSeconds = 0f,
                NextPenaltyAt = effectiveGrace,
                CleanProgress01 = 0f
            };
            worldLabel.RenderState(effectiveGrace, isPenaltyPhase: false, 0f, isPlayerCleaning: false, isEmployeeCleaning: false);
            activeSpills.Add(spill);

            // 오염 생성 시 철퍽 사운드 재생 (주 철퍽음 + 작은 물튀김 레이어)
            uiController?.AudioPlayer?.PlaySfx(StoreSfxId.SpillSplash, 0.92f);
            uiController?.AudioPlayer?.PlaySfx(StoreSfxId.SpillSplashSmall, 0.42f);

            SpillCountChanged?.Invoke(activeSpills.Count);
            uiController?.PushCommandFeedback(new VoiceCommandFeedback(
                CommandFeedbackKind.Info,
                string.Empty,
                "CLEAN_EVENT",
                $"[청소 이벤트] 손님이 바닥에 오염을 남겼습니다! (직접 [E] 꾹 눌러 청소하거나 알바에게 '청소해' 지시)"));
        }

        private GameObject BuildSplatterSpillVisual(int id, Vector3 flushPosition, float diameter, out FloorSpillVisualAnimator animator)
        {
            GameObject root = new GameObject($"FloorSpill_{id}");
            root.transform.SetParent(spillsContainer, false);
            root.transform.position = flushPosition;
            root.transform.rotation = Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f);

            BoxCollider triggerCollider = root.AddComponent<BoxCollider>();
            triggerCollider.isTrigger = true;
            float hitWidth = Mathf.Clamp(diameter * 0.95f, 0.92f, 1.32f);
            triggerCollider.size = new Vector3(hitWidth, 0.16f, hitWidth);
            triggerCollider.center = new Vector3(0f, 0.08f, 0f);

            GameObject quad = new GameObject("SpillSplatterQuad");
            quad.transform.SetParent(root.transform, false);
            // Quad는 로컬 XY 평면(-Z가 앞면)이므로 +90 X 회전으로 바닥(XZ)에 완전히 밀착시킨다.
            quad.transform.localPosition = Vector3.zero;
            quad.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);

            float stretch = UnityEngine.Random.Range(0.92f, 1.10f);
            quad.transform.localScale = new Vector3(diameter * stretch, diameter / stretch, 1f);

            MeshFilter mf = quad.AddComponent<MeshFilter>();
            mf.sharedMesh = cachedQuadMesh;

            MeshRenderer rend = quad.AddComponent<MeshRenderer>();
            rend.sharedMaterial = sharedSpillMaterial;
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            rend.receiveShadows = true;

            animator = root.AddComponent<FloorSpillVisualAnimator>();
            FloorSpillLiquidType liquidType = PickRandomLiquidType();
            int variant = (id - 1 + UnityEngine.Random.Range(0, 4)) % 4;
            bool mirror = UnityEngine.Random.value < 0.5f;
            float seed = UnityEngine.Random.Range(1f, 999f);
            animator.Initialize(rend, liquidType, variant, mirror, seed, animateSpread: true, durationSeconds: 0.45f);

            return root;
        }

        private Font ResolveLabelFont()
        {
            if (cachedLabelFont != null) return cachedLabelFont;

            GameObject canvasObj = GameObject.Find("ManualInteractCanvas");
            Text sample = canvasObj != null ? canvasObj.GetComponentInChildren<Text>(true) : null;
            if (sample != null && sample.font != null)
            {
                cachedLabelFont = sample.font;
                return cachedLabelFont;
            }

            Text anyText = FindAnyObjectByType<Text>();
            if (anyText != null && anyText.font != null)
            {
                cachedLabelFont = anyText.font;
                return cachedLabelFont;
            }

            cachedLabelFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            return cachedLabelFont;
        }

        private static FloorSpillLiquidType PickRandomLiquidType()
        {
            float r = UnityEngine.Random.value;
            if (r < 0.42f) return FloorSpillLiquidType.DirtyWater;
            if (r < 0.72f) return FloorSpillLiquidType.SpilledCoffee;
            if (r < 0.87f) return FloorSpillLiquidType.MuddyWater;
            if (r < 0.94f) return FloorSpillLiquidType.GreenLiquid;
            return FloorSpillLiquidType.RedLiquid;
        }

        private float ResolveExactFloorSurfaceY(Vector3 worldPos)
        {
            if (!hasCachedFloorTopY)
            {
                cachedFloorTopY = FindStoreFloorTopYFallback();
                hasCachedFloorTopY = true;
            }

            Vector3 rayOrigin = new Vector3(worldPos.x, cachedFloorTopY + 0.65f, worldPos.z);
            RaycastHit[] hits = Physics.RaycastAll(rayOrigin, Vector3.down, 1.4f, ~0, QueryTriggerInteraction.Ignore);
            float bestFloorY = cachedFloorTopY;
            bool foundNamedFloor = false;
            float bestNamedDist = float.MaxValue;
            float bestGenericDist = float.MaxValue;

            for (int i = 0; i < hits.Length; i++)
            {
                RaycastHit hit = hits[i];
                if (hit.collider == null || hit.normal.y < 0.94f) continue;

                Transform tr = hit.collider.transform;
                string colName = tr != null ? tr.name : string.Empty;
                bool isFloorName =
                    colName.IndexOf("Floor", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    colName.IndexOf("Tile", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    colName.IndexOf("Ground", StringComparison.OrdinalIgnoreCase) >= 0;

                float delta = Mathf.Abs(hit.point.y - cachedFloorTopY);
                if (isFloorName && delta <= 0.25f && delta < bestNamedDist)
                {
                    bestNamedDist = delta;
                    bestFloorY = hit.point.y;
                    foundNamedFloor = true;
                }
                else if (!foundNamedFloor && delta <= 0.08f && delta < bestGenericDist)
                {
                    bestGenericDist = delta;
                    bestFloorY = hit.point.y;
                }
            }

            return bestFloorY;
        }

        private static float FindStoreFloorTopYFallback()
        {
            string[] mapRootNames = { "ConvenienceStore_Map", "ConvenienceStore" };
            for (int i = 0; i < mapRootNames.Length; i++)
            {
                GameObject mapRoot = GameObject.Find(mapRootNames[i]);
                if (mapRoot == null) continue;

                Transform floorTr = mapRoot.transform.Find("Architecture/Floor") ?? mapRoot.transform.Find("Floor");
                if (floorTr == null) continue;

                Renderer rend = floorTr.GetComponent<Renderer>();
                if (rend != null) return rend.bounds.max.y;

                Collider col = floorTr.GetComponent<Collider>();
                if (col != null) return col.bounds.max.y;
            }

            GameObject storeFloor = GameObject.Find("StoreFloor");
            if (storeFloor != null)
            {
                Renderer rend = storeFloor.GetComponent<Renderer>();
                if (rend != null) return rend.bounds.max.y;
            }

            return 0f;
        }

        private void EnsureSpillContainerAndMaterials()
        {
            if (spillsContainer == null)
            {
                GameObject containerObj = new GameObject("Store_FloorSpills");
                spillsContainer = containerObj.transform;
            }

            if (cachedQuadMesh == null)
            {
                GameObject tmp = GameObject.CreatePrimitive(PrimitiveType.Quad);
                MeshFilter tmpFilter = tmp.GetComponent<MeshFilter>();
                if (tmpFilter != null) cachedQuadMesh = tmpFilter.sharedMesh;
                Destroy(tmp);
            }

            if (sharedSpillMaterial == null)
            {
                Material resourceMat = Resources.Load<Material>("Spills/Mat_DirtyWaterSpill");
                if (resourceMat != null && resourceMat.shader != null)
                {
                    sharedSpillMaterial = resourceMat;
                    ownsSpillMaterialInstance = false;
                }
            }

            if (sharedSpillMaterial == null)
            {
                Shader spillShader =
                    Resources.Load<Shader>("Spills/URP_DirtyWaterSpill") ??
                    Shader.Find("ConvenienceStore/URP_DirtyWaterSpill");
                if (spillShader != null)
                {
                    sharedSpillMaterial = new Material(spillShader) { name = "Runtime_DirtyWaterSpill" };
                    Texture2D atlas = Resources.Load<Texture2D>("Spills/Tex_FloorSpillSplatterAtlas");
                    if (atlas != null) sharedSpillMaterial.SetTexture("_SplatterAtlas", atlas);
                    ownsSpillMaterialInstance = true;
                }
                else
                {
                    Shader fallbackShader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                    if (fallbackShader != null)
                    {
                        sharedSpillMaterial = new Material(fallbackShader)
                        {
                            name = "Fallback_DirtyWaterSpill",
                            color = new Color(0.18f, 0.24f, 0.26f, 1f)
                        };
                        ownsSpillMaterialInstance = true;
                    }
                }
            }
        }

        private void TickActiveSpillPenalties(float dt)
        {
            float effectiveGrace = Mathf.Max(4f, graceSecondsBeforePenalty * pressureTimeScale);
            for (int i = 0; i < activeSpills.Count; i++)
            {
                ActiveSpill spill = activeSpills[i];
                bool beingCleaned = spill.IsBeingCleanedByPlayer || spill.IsBeingCleanedByEmployee;
                if (!beingCleaned)
                {
                    spill.AgeSeconds += dt;
                    if (spill.AgeSeconds >= spill.NextPenaltyAt)
                    {
                        float effectiveInterval = Mathf.Max(4f, penaltyIntervalSeconds * pressureTimeScale);
                        float repPenalty = Mathf.Max(1f, Mathf.Round(cleanlinessReputationPenaltyPerTick * pressurePenaltyMultiplier));
                        spill.NextPenaltyAt += effectiveInterval;
                        uiController?.NotifyEventReputationPenalty("바닥 오염 방치", repPenalty);
                        CleanlinessPenaltyTriggered?.Invoke(activeSpills.Count, 0);
                        uiController?.AudioPlayer?.PlaySfx(StoreSfxId.ReactionComplain);

                        string msg = $"[청결 평가 하락] 바닥 오염 미처리로 매장 평가가 하락했습니다! (남은 오염 {activeSpills.Count}곳)";
                        uiController?.PushCommandFeedback(new VoiceCommandFeedback(
                            CommandFeedbackKind.SystemOrMoveError,
                            string.Empty,
                            "CLEAN_PENALTY",
                            msg));
                    }
                }

                float remain = Mathf.Max(0f, spill.NextPenaltyAt - spill.AgeSeconds);
                bool isPenaltyPhase = spill.AgeSeconds >= effectiveGrace;
                spill.WorldLabel?.RenderState(
                    remain,
                    isPenaltyPhase,
                    spill.CleanProgress01,
                    spill.IsBeingCleanedByPlayer,
                    spill.IsBeingCleanedByEmployee);
            }
        }

        public bool TryGetLookedAtSpillPrompt(Camera cam, out string prompt, out int spillId)
        {
            prompt = string.Empty;
            spillId = -1;
            if (cam == null || activeSpills.Count == 0) return false;

            float maxDist = Mathf.Clamp(playerCleanInteractDistance, 1.2f, 4.0f);
            Ray ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            RaycastHit[] hits = Physics.RaycastAll(ray, maxDist, ~0, QueryTriggerInteraction.Collide);
            Transform playerRoot = cam.transform.root;
            float bestDist = float.MaxValue;
            ActiveSpill matched = null;

            for (int i = 0; i < hits.Length; i++)
            {
                Transform tr = hits[i].transform;
                if (tr == null) continue;
                if (playerRoot != null && (tr == playerRoot || tr.IsChildOf(playerRoot))) continue;

                FloorSpillMarker marker = tr.GetComponentInParent<FloorSpillMarker>();
                if (marker != null && hits[i].distance < bestDist)
                {
                    ActiveSpill candidate = FindSpillById(marker.SpillId);
                    if (candidate != null)
                    {
                        bestDist = hits[i].distance;
                        matched = candidate;
                    }
                }
            }

            if (matched == null)
            {
                Vector3 origin = cam.transform.position;
                Vector3 forward = cam.transform.forward;
                float bestConeDist = 2.3f;
                for (int i = 0; i < activeSpills.Count; i++)
                {
                    ActiveSpill spill = activeSpills[i];
                    Vector3 toSpill = spill.Position - origin;
                    float dist = toSpill.magnitude;
                    if (dist <= 0.1f || dist > bestConeDist) continue;
                    if (Vector3.Dot(forward, toSpill / dist) >= 0.86f)
                    {
                        bestConeDist = dist;
                        matched = spill;
                    }
                }
            }

            if (matched == null) return false;

            spillId = matched.Id;
            int pct = Mathf.Clamp(Mathf.RoundToInt(matched.CleanProgress01 * 100f), 0, 100);
            float holdDuration = Mathf.Clamp(playerCleanHoldSeconds, 2.0f, 3.0f);
            if (matched.IsBeingCleanedByPlayer)
            {
                float remainHold = Mathf.Max(0f, (1f - matched.CleanProgress01) * holdDuration);
                prompt = $"[E]  꾹 눌러 바닥 오염 닦는 중... {pct}% ({remainHold:F1}초)";
            }
            else if (matched.CleanProgress01 > 0.01f)
            {
                prompt = $"[E]  꾹 눌러 이어서 닦기 ({pct}%)";
            }
            else
            {
                prompt = $"[E]  꾹 눌러 바닥 오염 닦기 ({holdDuration:F1}초)";
            }
            return true;
        }

        public bool TickPlayerCleaningHold(int spillId, Camera playerCam, float dt)
        {
            ActiveSpill spill = FindSpillById(spillId);
            if (spill == null)
            {
                StopPlayerCleaningHold();
                return false;
            }

            if (playerCleaningSpillId >= 0 && playerCleaningSpillId != spillId)
            {
                ActiveSpill prev = FindSpillById(playerCleaningSpillId);
                if (prev != null) prev.IsBeingCleanedByPlayer = false;
            }

            playerCleaningSpillId = spillId;
            spill.IsBeingCleanedByPlayer = true;

            float holdDuration = Mathf.Clamp(playerCleanHoldSeconds, 2.0f, 3.0f);
            spill.CleanProgress01 = Mathf.Clamp01(spill.CleanProgress01 + Mathf.Max(0f, dt) / holdDuration);
            spill.VisualAnimator?.SetCleanProgress(spill.CleanProgress01);
            UpdateFirstPersonWipeVisual(playerCam, active: true, dt);
            SyncSweepLoopAudio();

            if (spill.CleanProgress01 >= 1f)
            {
                StopPlayerCleaningHold();
                return CleanSpillByPlayer(spillId);
            }

            return false;
        }

        public void StopPlayerCleaningHold()
        {
            if (playerCleaningSpillId >= 0)
            {
                ActiveSpill prev = FindSpillById(playerCleaningSpillId);
                if (prev != null) prev.IsBeingCleanedByPlayer = false;
                playerCleaningSpillId = -1;
            }

            UpdateFirstPersonWipeVisual(null, active: false, 0f);
            SyncSweepLoopAudio();
        }

        public bool UpdateEmployeeSpillCleaning(int spillId, Vector3 employeePosition, float progress01, bool isCleaning)
        {
            ActiveSpill target = FindSpillById(spillId);
            if (target == null && isCleaning &&
                TryGetNearestSpillPosition(employeePosition, out Vector3 nearPos, out int nearId) &&
                (nearPos - employeePosition).sqrMagnitude <= 4.5f)
            {
                target = FindSpillById(nearId);
            }

            if (employeeCleaningSpillId >= 0 && (target == null || target.Id != employeeCleaningSpillId || !isCleaning))
            {
                ActiveSpill prev = FindSpillById(employeeCleaningSpillId);
                if (prev != null) prev.IsBeingCleanedByEmployee = false;
                employeeCleaningSpillId = -1;
            }

            if (isCleaning && target != null)
            {
                employeeCleaningSpillId = target.Id;
                target.IsBeingCleanedByEmployee = true;
                target.CleanProgress01 = Mathf.Max(target.CleanProgress01, Mathf.Clamp01(progress01));
                target.VisualAnimator?.SetCleanProgress(target.CleanProgress01);
                employeeSweepAudioRequested = true;
                SyncSweepLoopAudio();
                return true;
            }

            employeeSweepAudioRequested = false;
            SyncSweepLoopAudio();
            return false;
        }

        public void SetEmployeeSweepAudioActive(bool active)
        {
            employeeSweepAudioRequested = active;
            if (!active && employeeCleaningSpillId >= 0)
            {
                ActiveSpill prev = FindSpillById(employeeCleaningSpillId);
                if (prev != null) prev.IsBeingCleanedByEmployee = false;
                employeeCleaningSpillId = -1;
            }
            SyncSweepLoopAudio();
        }

        private void StopAllCleaningAudioAndVisuals()
        {
            if (playerCleaningSpillId >= 0)
            {
                ActiveSpill prev = FindSpillById(playerCleaningSpillId);
                if (prev != null) prev.IsBeingCleanedByPlayer = false;
                playerCleaningSpillId = -1;
            }

            if (employeeCleaningSpillId >= 0)
            {
                ActiveSpill prev = FindSpillById(employeeCleaningSpillId);
                if (prev != null) prev.IsBeingCleanedByEmployee = false;
                employeeCleaningSpillId = -1;
            }

            employeeSweepAudioRequested = false;
            UpdateFirstPersonWipeVisual(null, active: false, 0f);
            SyncSweepLoopAudio(forceStop: true);
        }

        private void SyncSweepLoopAudio(bool forceStop = false)
        {
            bool shouldPlay = !forceStop && (playerCleaningSpillId >= 0 || employeeCleaningSpillId >= 0 || employeeSweepAudioRequested);
            StoreAudioManager audioMgr = uiController != null ? uiController.AudioPlayer as StoreAudioManager : null;
            if (audioMgr == null) audioMgr = FindAnyObjectByType<StoreAudioManager>();
            audioMgr?.SetSpillSweepLoopActive(shouldPlay, playerCleaningSpillId >= 0 ? 0.90f : 0.72f);
        }

        private void UpdateFirstPersonWipeVisual(Camera playerCam, bool active, float dt)
        {
            if (!active || playerCam == null)
            {
                if (firstPersonWipeToolObj != null && firstPersonWipeToolObj.activeSelf)
                {
                    firstPersonWipeToolObj.SetActive(false);
                }
                return;
            }

            EnsureFirstPersonWipeTool(playerCam.transform);
            if (firstPersonWipeToolObj == null) return;

            if (!firstPersonWipeToolObj.activeSelf)
            {
                firstPersonWipeToolObj.SetActive(true);
            }

            firstPersonWipePhase += Mathf.Max(0f, dt);
            float sweep = Mathf.Sin(firstPersonWipePhase * 9.5f);
            float lift = Mathf.Abs(Mathf.Cos(firstPersonWipePhase * 9.5f)) * 0.028f;
            firstPersonWipeToolObj.transform.localPosition = new Vector3(0.24f + sweep * 0.18f, -0.32f + lift, 0.66f);
            firstPersonWipeToolObj.transform.localRotation = Quaternion.Euler(28f + lift * 60f, -14f + sweep * 16f, -12f - sweep * 15f);
        }

        private void EnsureFirstPersonWipeTool(Transform camTransform)
        {
            if (camTransform == null) return;
            if (firstPersonWipeToolObj != null)
            {
                if (firstPersonWipeAttachedCam != camTransform)
                {
                    firstPersonWipeToolObj.transform.SetParent(camTransform, false);
                    firstPersonWipeAttachedCam = camTransform;
                }
                return;
            }

            firstPersonWipeAttachedCam = camTransform;
            firstPersonWipeToolObj = new GameObject("FirstPersonMopWipeTool");
            firstPersonWipeToolObj.transform.SetParent(camTransform, false);

            GameObject broomPrefab = Resources.Load<GameObject>("Tools/Broom/Broom_001")
                                     ?? Resources.Load<GameObject>("Tools/Broom/Broom_002");
            if (broomPrefab != null)
            {
                GameObject broomVisual = Instantiate(broomPrefab, firstPersonWipeToolObj.transform, false);
                broomVisual.name = "Broom_Visual";
                // Broom_001 FBX: Y=0 빗솔 바닥, +Y=손잡이(1.76m), Z축이 넓은 빗솔 폭(0.33m) → Y축 90도 회전해 1인칭 좌우 폭 정렬
                broomVisual.transform.localPosition = new Vector3(0f, -0.14f, 0f);
                broomVisual.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
                broomVisual.transform.localScale = Vector3.one * 0.56f;

                Collider[] broomCols = broomVisual.GetComponentsInChildren<Collider>(true);
                for (int i = 0; i < broomCols.Length; i++)
                {
                    if (broomCols[i] != null) Destroy(broomCols[i]);
                }

                Renderer[] broomRends = broomVisual.GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < broomRends.Length; i++)
                {
                    if (broomRends[i] == null) continue;
                    broomRends[i].shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    broomRends[i].receiveShadows = false;
                }
            }
            else
            {
                Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                Material handleMat = lit != null ? new Material(lit) { color = new Color(0.68f, 0.50f, 0.30f, 1f) } : null;
                Material clampMat = lit != null ? new Material(lit) { color = new Color(0.18f, 0.22f, 0.28f, 1f) } : null;
                Material padMat = lit != null ? new Material(lit) { color = new Color(0.22f, 0.68f, 0.62f, 1f) } : null;
                if (handleMat != null) transientWipeMaterials.Add(handleMat);
                if (clampMat != null) transientWipeMaterials.Add(clampMat);
                if (padMat != null) transientWipeMaterials.Add(padMat);

                CreateWipeToolPrimitive(PrimitiveType.Cylinder, "Handle", firstPersonWipeToolObj.transform,
                    new Vector3(0f, 0.22f, 0f), Vector3.zero, new Vector3(0.028f, 0.28f, 0.028f), handleMat);
                CreateWipeToolPrimitive(PrimitiveType.Cube, "Clamp", firstPersonWipeToolObj.transform,
                    new Vector3(0f, -0.04f, 0f), Vector3.zero, new Vector3(0.22f, 0.036f, 0.08f), clampMat);
                CreateWipeToolPrimitive(PrimitiveType.Cube, "MopPad", firstPersonWipeToolObj.transform,
                    new Vector3(0f, -0.075f, 0f), Vector3.zero, new Vector3(0.27f, 0.042f, 0.115f), padMat);
            }

            firstPersonWipeToolObj.SetActive(false);
        }

        private static void CreateWipeToolPrimitive(
            PrimitiveType type,
            string name,
            Transform parent,
            Vector3 localPos,
            Vector3 localEuler,
            Vector3 localScale,
            Material mat)
        {
            GameObject part = GameObject.CreatePrimitive(type);
            part.name = name;
            part.transform.SetParent(parent, false);
            part.transform.localPosition = localPos;
            part.transform.localRotation = Quaternion.Euler(localEuler);
            part.transform.localScale = localScale;
            Collider col = part.GetComponent<Collider>();
            if (col != null) Destroy(col);
            Renderer r = part.GetComponent<Renderer>();
            if (r != null)
            {
                if (mat != null) r.sharedMaterial = mat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
            }
        }

        public bool CleanSpillByPlayer(int spillId)
        {
            if (playerCleaningSpillId == spillId)
            {
                StopPlayerCleaningHold();
            }
            if (!RemoveSpill(spillId)) return false;

            uiController?.AudioPlayer?.PlaySfx(StoreSfxId.WorkTaskComplete);
            uiController?.PushCommandFeedback(new VoiceCommandFeedback(
                CommandFeedbackKind.Accepted,
                string.Empty,
                "CLEAN_PLAYER",
                activeSpills.Count > 0
                    ? $"[점장 직접 청소] 바닥 오염을 치웠습니다! (남은 오염 {activeSpills.Count}곳)"
                    : "[점장 직접 청소] 바닥 오염을 깨끗이 치웠습니다!"));
            return true;
        }

        public bool TryGetNearestSpillPosition(Vector3 fromPosition, out Vector3 spillPosition, out int spillId)
        {
            spillPosition = Vector3.zero;
            spillId = -1;
            if (activeSpills.Count == 0) return false;

            ActiveSpill best = null;
            float bestSqr = float.MaxValue;
            for (int i = 0; i < activeSpills.Count; i++)
            {
                float sqr = (activeSpills[i].Position - fromPosition).sqrMagnitude;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    best = activeSpills[i];
                }
            }

            if (best == null) return false;
            spillPosition = best.Position;
            spillId = best.Id;
            return true;
        }

        public bool TryCleanSpillByEmployee(int spillId, Vector3 employeePosition, out int remainingSpills)
        {
            if (employeeCleaningSpillId == spillId)
            {
                employeeCleaningSpillId = -1;
                employeeSweepAudioRequested = false;
                SyncSweepLoopAudio();
            }

            bool removed = RemoveSpill(spillId);
            if (!removed && TryGetNearestSpillPosition(employeePosition, out Vector3 nearPos, out int nearId) &&
                (nearPos - employeePosition).sqrMagnitude <= 4.0f)
            {
                removed = RemoveSpill(nearId);
            }

            if (removed)
            {
                uiController?.AudioPlayer?.PlaySfx(StoreSfxId.WorkTaskComplete);
            }

            remainingSpills = activeSpills.Count;
            return removed;
        }

        private ActiveSpill FindSpillById(int spillId)
        {
            for (int i = 0; i < activeSpills.Count; i++)
            {
                if (activeSpills[i].Id == spillId) return activeSpills[i];
            }
            return null;
        }

        private bool RemoveSpill(int spillId)
        {
            for (int i = 0; i < activeSpills.Count; i++)
            {
                if (activeSpills[i].Id != spillId) continue;
                if (playerCleaningSpillId == spillId)
                {
                    playerCleaningSpillId = -1;
                    UpdateFirstPersonWipeVisual(null, active: false, 0f);
                }
                if (employeeCleaningSpillId == spillId)
                {
                    employeeCleaningSpillId = -1;
                    employeeSweepAudioRequested = false;
                }
                if (activeSpills[i].Root != null)
                {
                    Destroy(activeSpills[i].Root);
                }
                activeSpills.RemoveAt(i);
                SyncSweepLoopAudio();
                SpillCountChanged?.Invoke(activeSpills.Count);
                return true;
            }
            return false;
        }
    }
}
