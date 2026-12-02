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

        [Serializable]
        public struct StockSeedEntry
        {
            public string itemId;
            public int initialStock;
        }

        [Header("연동 대상")]
        [SerializeField] private StoreUiSessionController uiController;
        [SerializeField] private NpcPopulationController npcPopulation;

        [Header("포스기 상호작용 · 알바 자동 계산 설정")]
        [SerializeField] private float playerPosInteractDistance = 2.0f;
        [SerializeField] private float staffAutoCheckoutSeconds = 1.4f;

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
        public string SalesLogFilePath => Path.Combine(Application.persistentDataPath, DefaultSalesLogFileName);

        public event Action<StoreItemRecord, int> ItemSold;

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
            }

            if (!isPlayableInGame)
            {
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
            isNpcSubscribed = false;
        }

        private bool CanCustomerTakeTagFromShelf(string productTag)
        {
            EnsureInitialized();
            return ledger.HasStockForTag(productTag);
        }

        private void HandleCustomerProductPickedUp(int customerId, string productTag)
        {
            EnsureInitialized();
            if (!isShelfVisualsIndexed)
            {
                IndexSceneShelfVisuals(syncLedgerCounts: false);
            }

            saleRandomSeed = unchecked(saleRandomSeed * 1103515245 + 12345 + customerId * 31);

            if (pendingCustomerPickedItemIds.TryGetValue(customerId, out string oldReservedId))
            {
                ledger.ReturnPickedItemToShelf(oldReservedId);
                pendingCustomerPickedItemIds.Remove(customerId);
            }

            if (customerHiddenShelfVisuals.TryGetValue(customerId, out GameObject prevHiddenObj))
            {
                if (prevHiddenObj != null)
                {
                    prevHiddenObj.SetActive(true);
                }
                customerHiddenShelfVisuals.Remove(customerId);
            }

            if (ledger.TryPickupFromShelfByTag(productTag, saleRandomSeed, out StoreItemRecord picked))
            {
                pendingCustomerPickedItemIds[customerId] = picked.ItemId;
                GameObject hiddenVisual = HideOneShelfVisual(picked.ItemId, picked.Category);
                if (hiddenVisual != null)
                {
                    customerHiddenShelfVisuals[customerId] = hiddenVisual;
                }
                SyncInspectorMirror();
                uiController?.AudioPlayer?.PlaySfx(StoreSfxId.ItemPickupOrPlace);
            }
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
                SetPosPromptVisible(false, string.Empty);
                return;
            }

            // 카운터 위 긴급 전화기·담배·도둑 등 일차별 이벤트 상호작용이 직접 조준된 경우 우선 처리
            if (dailyEventsController != null &&
                dailyEventsController.TryGetLookedAtEventPrompt(
                    playerCamera,
                    out string eventPrompt,
                    out DailyEventInteractKind eventKind,
                    out int eventSubId))
            {
                SetPosPromptVisible(true, eventPrompt);
                Keyboard kb = Keyboard.current;
                if (kb != null && kb.eKey.wasPressedThisFrame)
                {
                    dailyEventsController.InteractByPlayer(eventKind, eventSubId);
                }
                return;
            }

            bool lookingAtSharedPos = IsPlayerLookingAtCounter(cashRegisterTransform, counterMonitorTransform, hasWaitingCustomer);
            if (lookingAtSharedPos)
            {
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
                SetPosPromptVisible(true, cleanPrompt);
                Keyboard kb = Keyboard.current;
                if (kb != null && kb.eKey.wasPressedThisFrame)
                {
                    cleanlinessController.CleanSpillByPlayer(lookedSpillId);
                }
                return;
            }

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
            if (!npcPopulation.TryGetCurrentCheckout(out int waitingId, out string productTag) || waitingId < 0)
            {
                return false;
            }

            int approvedCustomerId = waitingId;
            string targetItemId = null;
            if (pendingCustomerPickedItemIds.TryGetValue(approvedCustomerId, out string reservedId))
            {
                targetItemId = reservedId;
                pendingCustomerPickedItemIds.Remove(approvedCustomerId);
                customerHiddenShelfVisuals.Remove(approvedCustomerId);
            }
            else
            {
                saleRandomSeed = unchecked(saleRandomSeed * 1103515245 + 12345 + approvedCustomerId);
                if (ledger.TryPickupFromShelfByTag(productTag, saleRandomSeed, out StoreItemRecord fallbackPicked))
                {
                    targetItemId = fallbackPicked.ItemId;
                    HideOneShelfVisual(fallbackPicked.ItemId, fallbackPicked.Category);
                }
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
                    approvedCustomerId,
                    actorCode,
                    clockText,
                    out StoreItemRecord soldItem,
                    out int revenueWon))
            {
                return false;
            }

            SyncInspectorMirror();
            SaveSalesLogToDisk();

            ItemSold?.Invoke(soldItem, revenueWon);

            string actorLabel = isPlayerAction ? "점장 직접 계산[E]" : "알바 계산 완료";
            uiController?.PushCommandFeedback(
                new VoiceCommandFeedback(
                    CommandFeedbackKind.Accepted,
                    string.Empty,
                    $"POS_CHECKOUT (+{revenueWon:N0}원)",
                    $"[{actorLabel}] 손님#{approvedCustomerId} · [{soldItem.ProductTag}] {soldItem.DisplayName} +{revenueWon:N0}원 결제 완료! (당일 매출 {ledger.TodayRevenueWon:N0}원)"),
                playFeedbackSfx: false);

            if (!isPlayerAction)
            {
                TriggerStaffCheckoutAnimation();
            }

            // 삑 - 타자 - 코인 소리가 모두 끝난 뒤 손님이 계산대 위 물건을 다시 손에 들고 퇴장하도록 지연 완료
            TriggerCheckoutAudioAndRevenueRoll(
                startDisplayedRevenueWon,
                ledger.TodayRevenueWon,
                ledger.TodayUnitsSold,
                pendingCompleteCustomerId: approvedCustomerId,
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

            if (cashRegisterTransform == null)
            {
                GameObject regObj = GameObject.Find("Counter_CashRegister");
                if (regObj != null) cashRegisterTransform = regObj.transform;
            }

            if (counterMonitorTransform == null)
            {
                GameObject monObj = GameObject.Find("Counter_Monitor");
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
            if (checkoutSoundAndRollCoroutine != null)
            {
                StopCoroutine(checkoutSoundAndRollCoroutine);
                checkoutSoundAndRollCoroutine = null;
            }
            isCheckoutSoundInProgress = false;
            isCheckoutLaneConfigured = false;
            pendingCustomerPickedItemIds.Clear();
            customerHiddenShelfVisuals.Clear();
            RestoreAllShelfVisuals();
            staffCheckoutTimer = 0f;
            lastWaitingCustomerId = -1;
            ledger = new StoreInventoryLedger(StoreInventoryCatalog.CreateDefaultKoreanStoreItems());
            ApplyInitialStockSeeds();
            IndexSceneShelfVisuals(syncLedgerCounts: true);
            EnsureNpcShelfProductsConfigured();
            EnsureCleanlinessController();
            EnsureDailyEventsController();
            cleanlinessController?.ResetForDay(1);
            dailyEventsController?.ResetForDay(1);
            displayedTodayRevenueWon = 0;
            displayedTodayUnitsSold = 0;
            SyncInspectorMirror();
            SaveSalesLogToDisk();
        }

        public void BeginNextDay(int? explicitDayNumber = null)
        {
            EnsureInitialized();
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
            ledger.BeginNewDay();
            int targetDay = explicitDayNumber ?? (uiController != null ? uiController.CurrentDayNumber : 2);
            EnsureCleanlinessController();
            EnsureDailyEventsController();
            cleanlinessController?.ResetForDay(targetDay);
            dailyEventsController?.ResetForDay(targetDay);
            displayedTodayRevenueWon = 0;
            displayedTodayUnitsSold = 0;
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

        private GameObject HideOneShelfVisual(string itemId, StoreItemCategory category)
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

            if (shelfVisualsByCategory.TryGetValue(category, out List<GameObject> catList))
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
    }

    public sealed class FloorSpillMarker : MonoBehaviour
    {
        public int SpillId { get; internal set; }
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
            public float AgeSeconds;
            public float NextPenaltyAt;
        }

        private sealed class PendingSpillDrop
        {
            public Transform Customer;
            public float RemainingSeconds;
        }

        [Header("Day 2+ Floor Spill / Cleaning Event")]
        [SerializeField, Min(1)] private int minEventDay = 2;
        [SerializeField, Range(0f, 1f)] private float spillChancePerCustomerEntry = 0.40f;
        [SerializeField, Min(1)] private int maxActiveSpills = 4;
        [SerializeField, Min(3f)] private float graceSecondsBeforePenalty = 15f;
        [SerializeField, Min(3f)] private float penaltyIntervalSeconds = 10f;
        [SerializeField, Min(100)] private int revenuePenaltyPerTickWon = 500;
        [SerializeField] private float playerCleanInteractDistance = 2.6f;
        [Tooltip("Optional custom 3D spill/decal prefab. Leave empty to use built-in cube spill placeholder.")]
        [SerializeField] private GameObject customSpillPrefab;

        private StoreInventoryManager inventoryManager;
        private StoreUiSessionController uiController;
        private NpcPopulationController npcPopulation;
        private Transform spillsContainer;
        private Transform entranceAnchor;
        private Material sharedSpillMaterial;
        private Material sharedAccentMaterial;

        private readonly List<ActiveSpill> activeSpills = new List<ActiveSpill>();
        private readonly List<PendingSpillDrop> pendingDrops = new List<PendingSpillDrop>();
        private readonly HashSet<Transform> evaluatedCustomers = new HashSet<Transform>();
        private int nextSpillId = 1;
        private float nextCustomerScanTime;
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
            Vector3 desired = worldPos;
            desired.y = 0f;
            if (NavMesh.SamplePosition(desired, out NavMeshHit hit, 2.0f, NavMesh.AllAreas))
            {
                desired = hit.position;
            }
            SpawnSpillAt(desired);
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
            SpillCountChanged?.Invoke(0);
        }

        private void OnDestroy()
        {
            if (sharedSpillMaterial != null)
            {
                Destroy(sharedSpillMaterial);
                sharedSpillMaterial = null;
            }

            if (sharedAccentMaterial != null)
            {
                Destroy(sharedAccentMaterial);
                sharedAccentMaterial = null;
            }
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
                return;
            }

            int dayNumber = Mathf.Max(1, uiController.CurrentDayNumber);
            if (dayNumber < minEventDay) return;

            float dt = Time.deltaTime;
            if (Time.unscaledTime >= nextCustomerScanTime)
            {
                nextCustomerScanTime = Time.unscaledTime + 0.35f;
                ScanEnteringCustomersForSpills();
            }

            TickPendingSpillDrops(dt);
            TickActiveSpillPenalties(dt);
        }

        private void ScanEnteringCustomersForSpills()
        {
            if (npcPopulation == null) return;

            Transform npcRoot = npcPopulation.transform;
            if (entranceAnchor == null)
            {
                entranceAnchor = npcRoot.Find("Customer_Entrance");
            }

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
                if (activeSpills.Count + pendingDrops.Count >= maxActiveSpills) continue;
                if (UnityEngine.Random.value <= spillChancePerCustomerEntry)
                {
                    pendingDrops.Add(new PendingSpillDrop
                    {
                        Customer = child,
                        RemainingSeconds = UnityEngine.Random.Range(0.9f, 2.3f)
                    });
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
                if (activeSpills.Count >= maxActiveSpills) continue;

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
            if (desired.z > 3.6f || desired.x > 6.0f || desired.x < -6.5f)
            {
                desired = new Vector3(
                    Mathf.Clamp(desired.x, -4.5f, 4.5f),
                    0f,
                    UnityEngine.Random.Range(0.2f, 2.8f));
            }

            if (IsTooCloseToExistingSpill(desired))
            {
                Vector3 offset = new Vector3(
                    UnityEngine.Random.Range(-1.4f, 1.4f),
                    0f,
                    UnityEngine.Random.Range(-1.4f, 1.4f));
                Vector3 shifted = desired + offset;
                if (!IsTooCloseToExistingSpill(shifted))
                {
                    desired = shifted;
                }
            }

            return NavMesh.SamplePosition(desired, out NavMeshHit hit, 2.0f, NavMesh.AllAreas)
                ? hit.position
                : desired;
        }

        private bool IsTooCloseToExistingSpill(Vector3 point)
        {
            for (int i = 0; i < activeSpills.Count; i++)
            {
                if ((activeSpills[i].Position - point).sqrMagnitude < 1.44f)
                {
                    return true;
                }
            }
            return false;
        }

        private void SpawnSpillAt(Vector3 position)
        {
            EnsureSpillContainerAndMaterials();

            int id = nextSpillId++;
            GameObject root;
            if (customSpillPrefab != null)
            {
                root = Instantiate(customSpillPrefab, position, Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f), spillsContainer);
                root.name = $"FloorSpill_{id}";
                BoxCollider col = root.GetComponent<BoxCollider>();
                if (col == null)
                {
                    col = root.AddComponent<BoxCollider>();
                    col.size = new Vector3(1.05f, 0.35f, 1.05f);
                    col.center = new Vector3(0f, 0.16f, 0f);
                }
                col.isTrigger = true;
            }
            else
            {
                root = BuildCubeSpillVisual(id, position);
            }

            FloorSpillMarker marker = root.GetComponent<FloorSpillMarker>();
            if (marker == null)
            {
                marker = root.AddComponent<FloorSpillMarker>();
            }
            marker.SpillId = id;

            float effectiveGrace = Mathf.Max(4f, graceSecondsBeforePenalty * pressureTimeScale);
            activeSpills.Add(new ActiveSpill
            {
                Id = id,
                Position = position,
                Root = root,
                AgeSeconds = 0f,
                NextPenaltyAt = effectiveGrace
            });

            SpillCountChanged?.Invoke(activeSpills.Count);
            uiController?.PushCommandFeedback(new VoiceCommandFeedback(
                CommandFeedbackKind.Info,
                string.Empty,
                "CLEAN_EVENT",
                $"[청소 이벤트] 손님이 바닥에 오염을 남겼습니다! (현재 오염 {activeSpills.Count}곳 · 직접 [E] 청소하거나 알바에게 '청소해' 지시)"));
        }

        private GameObject BuildCubeSpillVisual(int id, Vector3 position)
        {
            GameObject root = new GameObject($"FloorSpill_{id}");
            root.transform.SetParent(spillsContainer, false);
            root.transform.position = position;
            root.transform.rotation = Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f);

            BoxCollider triggerCollider = root.AddComponent<BoxCollider>();
            triggerCollider.isTrigger = true;
            triggerCollider.size = new Vector3(1.05f, 0.35f, 1.05f);
            triggerCollider.center = new Vector3(0f, 0.16f, 0f);

            CreateSpillCubePart("MainPuddle", root.transform, Vector3.zero + Vector3.up * 0.018f, new Vector3(0.72f, 0.035f, 0.62f), sharedSpillMaterial);
            CreateSpillCubePart("SplatterA", root.transform, new Vector3(0.32f, 0.014f, 0.22f), new Vector3(0.26f, 0.028f, 0.24f), sharedSpillMaterial);
            CreateSpillCubePart("SplatterB", root.transform, new Vector3(-0.30f, 0.013f, -0.20f), new Vector3(0.20f, 0.025f, 0.18f), sharedSpillMaterial);
            CreateSpillCubePart("WarningRim", root.transform, new Vector3(0f, 0.008f, 0f), new Vector3(0.78f, 0.014f, 0.68f), sharedAccentMaterial);

            return root;
        }

        private static void CreateSpillCubePart(string name, Transform parent, Vector3 localPos, Vector3 localScale, Material mat)
        {
            GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = name;
            cube.transform.SetParent(parent, false);
            cube.transform.localPosition = localPos;
            cube.transform.localScale = localScale;
            Collider col = cube.GetComponent<Collider>();
            if (col != null) Destroy(col);
            Renderer rend = cube.GetComponent<Renderer>();
            if (rend != null && mat != null)
            {
                rend.sharedMaterial = mat;
                rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
        }

        private void EnsureSpillContainerAndMaterials()
        {
            if (spillsContainer == null)
            {
                GameObject containerObj = new GameObject("Store_FloorSpills");
                spillsContainer = containerObj.transform;
            }

            Shader litShader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            if (sharedSpillMaterial == null && litShader != null)
            {
                sharedSpillMaterial = new Material(litShader)
                {
                    color = new Color(0.24f, 0.18f, 0.09f, 1f)
                };
                if (sharedSpillMaterial.HasProperty("_Smoothness"))
                {
                    sharedSpillMaterial.SetFloat("_Smoothness", 0.72f);
                }
            }

            if (sharedAccentMaterial == null && litShader != null)
            {
                sharedAccentMaterial = new Material(litShader)
                {
                    color = new Color(0.72f, 0.45f, 0.10f, 1f)
                };
            }
        }

        private void TickActiveSpillPenalties(float dt)
        {
            for (int i = 0; i < activeSpills.Count; i++)
            {
                ActiveSpill spill = activeSpills[i];
                spill.AgeSeconds += dt;
                if (spill.AgeSeconds < spill.NextPenaltyAt) continue;

                float effectiveInterval = Mathf.Max(4f, penaltyIntervalSeconds * pressureTimeScale);
                int effectivePenalty = Mathf.Max(100, Mathf.RoundToInt(revenuePenaltyPerTickWon * pressurePenaltyMultiplier));
                spill.NextPenaltyAt += effectiveInterval;
                int deducted = inventoryManager.ApplyCleanlinessPenaltyWon(effectivePenalty);
                CleanlinessPenaltyTriggered?.Invoke(activeSpills.Count, effectivePenalty);
                uiController?.AudioPlayer?.PlaySfx(StoreSfxId.ReactionComplain);

                string msg = deducted > 0
                    ? $"[청결 패널티] 바닥 오염 미처리로 매출 -{deducted:N0}원 차감! (남은 오염 {activeSpills.Count}곳)"
                    : $"[청결 경고] 바닥 오염을 치워주세요! 미처리 시 매출이 차감됩니다. (남은 오염 {activeSpills.Count}곳)";
                uiController?.PushCommandFeedback(new VoiceCommandFeedback(
                    CommandFeedbackKind.SystemOrMoveError,
                    string.Empty,
                    $"CLEAN_PENALTY (-{deducted:N0}원)",
                    msg));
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
            float remain = Mathf.Max(0f, matched.NextPenaltyAt - matched.AgeSeconds);
            prompt = matched.AgeSeconds >= graceSecondsBeforePenalty
                ? "[E]  바닥 오염 직접 청소하기 (매출 차감 중!)"
                : $"[E]  바닥 오염 직접 청소하기 (패널티까지 {Mathf.CeilToInt(remain)}초)";
            return true;
        }

        public bool CleanSpillByPlayer(int spillId)
        {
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
                if (activeSpills[i].Root != null)
                {
                    Destroy(activeSpills[i].Root);
                }
                activeSpills.RemoveAt(i);
                SpillCountChanged?.Invoke(activeSpills.Count);
                return true;
            }
            return false;
        }
    }
}
