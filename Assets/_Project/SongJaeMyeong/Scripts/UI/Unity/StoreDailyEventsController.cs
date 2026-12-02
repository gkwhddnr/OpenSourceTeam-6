using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using OpenSourceTeam6.Customers.Unity;
using OpenSourceTeam6.UI.Core;
using UnityEngine;
using UnityEngine.AI;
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
        EmergencyPhone = 7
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
            "던힐 민트"
        };

        private static readonly Color[] CigaretteBrandColors =
        {
            new Color(0.86f, 0.16f, 0.18f, 1f),
            new Color(0.16f, 0.48f, 0.90f, 1f),
            new Color(0.14f, 0.80f, 0.62f, 1f)
        };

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
            WalkingToSeat = 0,
            SittingDown = 1,
            Eating = 2,
            Leaving = 3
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
            public GameObject NpcRoot;
            public NpcCharacterAnimation Animation;
            public GameObject MealRoot;
            public Vector3[] PathCorners;
            public int PathCornerIndex;
            public bool SeatHeightAligned;
        }

        private sealed class ActiveMessyShelf
        {
            public int Id;
            public string ShelfLabel;
            public Vector3 Position;
            public GameObject Root;
            public float AgeSeconds;
            public float NextPenaltyAt;
        }

        [Header("Auto Scheduler Settings (Demo)")]
        [SerializeField] private bool autoEventsEnabled = true;
        [SerializeField, Min(3f)] private float autoEventMinIntervalSeconds = 18f;
        [SerializeField, Min(5f)] private float autoEventMaxIntervalSeconds = 28f;
        [SerializeField, Min(1.5f)] private float playerInteractDistance = 3.2f;

        [Header("Base Timers & Penalties (Scaled by Day 7 Auditor)")]
        [SerializeField] private float cigaretteOrderLimitSeconds = 25f;
        [SerializeField] private int cigaretteRewardWon = 4500;
        [SerializeField] private int cigaretteFailPenaltyWon = 1500;

        [SerializeField] private float diningEatDurationSeconds = 5.5f;
        [SerializeField] private float trashGraceSeconds = 20f;
        [SerializeField] private float trashPenaltyIntervalSeconds = 12f;
        [SerializeField] private int trashPenaltyWon = 500;

        [SerializeField] private float messyShelfGraceSeconds = 20f;
        [SerializeField] private float messyShelfPenaltyIntervalSeconds = 12f;
        [SerializeField] private int messyShelfPenaltyWon = 700;

        [SerializeField] private float rainStormDurationSeconds = 26f;
        [SerializeField] private float floodRisePerSecond = 0.055f;
        [SerializeField] private float floodDrainPerInteract = 0.38f;
        [SerializeField] private float floodCustomerEvictThreshold = 0.75f;
        [SerializeField] private int floodPenaltyWon = 800;

        [SerializeField] private float shoplifterLimitSeconds = 13f;
        [SerializeField] private int shoplifterEscapePenaltyWon = 3500;
        [SerializeField] private float arsonistLimitSeconds = 13f;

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

        // Day 3: Cigarette rack + active order
        private readonly GameObject[] cigarettePackObjects = new GameObject[3];
        private bool hasCigaretteOrder;
        private int requestedCigaretteIndex = -1;
        private int playerHeldCigaretteIndex = -1;
        private float cigaretteRemainingSeconds;
        private GameObject cigaretteCustomerObj;

        // Day 4: Dining customer -> Dining trash + Messy shelf
        private readonly List<ActiveDiningCustomer> activeDiningCustomers = new List<ActiveDiningCustomer>();
        private readonly List<ActiveTrashSpot> activeTrashes = new List<ActiveTrashSpot>();
        private readonly List<ActiveMessyShelf> activeMessyShelves = new List<ActiveMessyShelf>();
        private GameObject troublemakerNpcObj;
        private float troublemakerDespawnTimer;
        private NpcCharacterRoster cachedRoster;

        // Day 5: Rain & Flooding + Floor drain
        private GameObject floorDrainObj;
        private Vector3 floorDrainPos;
        private GameObject floodPlaneObj;
        private bool isRainStormActive;
        private float rainStormRemainingSeconds;
        private float floodLevel01;
        private float floodPenaltyTickTimer;
        private bool customersBlockedByFlood;

        // Day 6: Shoplifter + Arsonist + Emergency Phone
        private GameObject emergencyPhoneObj;
        private Renderer emergencyPhoneBeaconRenderer;
        private bool hasShoplifter;
        private GameObject shoplifterObj;
        private Vector3 shoplifterEscapeTarget;
        private float shoplifterRemainingSeconds;

        private bool hasArsonist;
        private GameObject arsonistObj;
        private float arsonistRemainingSeconds;

        // Day 7: HQ Auditor
        private bool isAuditorActive;
        private GameObject auditorObj;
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
        public float TimeLimitScale => DailyEventRules.GetTimeLimitScale(isAuditorActive);
        public float PenaltyMultiplier => DailyEventRules.GetPenaltyMultiplier(isAuditorActive);

        public int ActiveTotalEventCount =>
            (cleanlinessController != null ? cleanlinessController.ActiveSpillCount : 0) +
            (hasCigaretteOrder ? 1 : 0) +
            activeDiningCustomers.Count +
            activeTrashes.Count +
            activeMessyShelves.Count +
            (isRainStormActive || floodLevel01 > 0.05f ? 1 : 0) +
            (hasShoplifter ? 1 : 0) +
            (hasArsonist ? 1 : 0);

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
            ClearCigaretteOrder();

            for (int i = 0; i < activeDiningCustomers.Count; i++)
            {
                if (activeDiningCustomers[i].MealRoot != null) Destroy(activeDiningCustomers[i].MealRoot);
                if (activeDiningCustomers[i].NpcRoot != null) Destroy(activeDiningCustomers[i].NpcRoot);
            }
            activeDiningCustomers.Clear();

            for (int i = 0; i < activeTrashes.Count; i++)
            {
                if (activeTrashes[i].Root != null) Destroy(activeTrashes[i].Root);
            }
            activeTrashes.Clear();

            for (int i = 0; i < activeMessyShelves.Count; i++)
            {
                if (activeMessyShelves[i].Root != null) Destroy(activeMessyShelves[i].Root);
            }
            activeMessyShelves.Clear();

            if (troublemakerNpcObj != null)
            {
                Destroy(troublemakerNpcObj);
                troublemakerNpcObj = null;
            }
            troublemakerDespawnTimer = 0f;

            isRainStormActive = false;
            rainStormRemainingSeconds = 0f;
            floodLevel01 = 0f;
            floodPenaltyTickTimer = 0f;
            UpdateFloodPlaneVisual();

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
                                    !uiController.IsTransitionFading;

            if (!isPlayableInGame)
            {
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

            TickCigaretteOrder(dt);
            TickDiningCustomers(dt);
            TickDiningTrash(dt);
            TickMessyShelves(dt);
            TickRainAndFlooding(dt);
            TickShoplifter(dt);
            TickArsonist(dt);
            TickHqAuditor(dt);
            UpdateAlertBanner();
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
                    if (cleanlinessController != null)
                    {
                        cleanlinessController.DebugSpawnSpillNow();
                        return true;
                    }
                    return false;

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
            UpdateFloodPlaneVisual();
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
                    Vector3 spawnPos = SampleNavMeshOrFallback(auditorPatrolPoints[0]);
                    auditorObj = BuildDemoNpcVisual(
                        "Demo_HqAuditor_NPC",
                        spawnPos,
                        new Color(0.12f, 0.18f, 0.34f, 1f),
                        new Color(0.95f, 0.96f, 0.98f, 1f),
                        addClipboard: true);
                    auditorWaypointIndex = 1;
                }
                else
                {
                    auditorObj.SetActive(true);
                }

                if (announce)
                {
                    NotifyFeedback(
                        CommandFeedbackKind.SystemOrMoveError,
                        "AUDITOR_ON",
                        "[7일차 본사 감사관] 본사 감사관이 매장을 점검 중입니다! 모든 이벤트 제한시간 40% 단축 · 패널티 1.5배!");
                    uiController?.AudioPlayer?.PlaySfx(StoreSfxId.StoreDoorChime);
                }
            }
            else
            {
                if (auditorObj != null)
                {
                    Destroy(auditorObj);
                    auditorObj = null;
                }

                if (announce)
                {
                    NotifyFeedback(
                        CommandFeedbackKind.Info,
                        "AUDITOR_OFF",
                        "[본사 감사관] 감사관이 매장을 떠났습니다. 이벤트 제한시간이 정상으로 돌아옵니다.");
                }
            }

            UpdateAlertBanner();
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
            if (DailyEventRules.IsUnlockedOnDay(DailyEventType.CigaretteOrder, currentDay) && !hasCigaretteOrder)
            {
                candidates.Add(DailyEventType.CigaretteOrder);
            }
            if (DailyEventRules.IsUnlockedOnDay(DailyEventType.DiningTrash, currentDay) &&
                activeTrashes.Count + activeDiningCustomers.Count < 2)
            {
                candidates.Add(DailyEventType.DiningTrash);
            }
            if (DailyEventRules.IsUnlockedOnDay(DailyEventType.MessyShelf, currentDay) && activeMessyShelves.Count < 2)
            {
                candidates.Add(DailyEventType.MessyShelf);
            }
            if (DailyEventRules.IsUnlockedOnDay(DailyEventType.RainFlooding, currentDay) && !isRainStormActive && !hasTriggeredRainThisDay)
            {
                candidates.Add(DailyEventType.RainFlooding);
            }
            if (DailyEventRules.IsUnlockedOnDay(DailyEventType.Shoplifter, currentDay) && !hasShoplifter)
            {
                candidates.Add(DailyEventType.Shoplifter);
            }
            if (DailyEventRules.IsUnlockedOnDay(DailyEventType.Arsonist, currentDay) && !hasArsonist)
            {
                candidates.Add(DailyEventType.Arsonist);
            }

            if (candidates.Count == 0) return;

            DailyEventType chosen = candidates[Random.Range(0, candidates.Count)];
            TriggerEvent(chosen);
        }

        // =========================================================================
        // Day 3: Cigarette Order Event
        // =========================================================================

        private bool StartCigaretteOrder()
        {
            if (hasCigaretteOrder) return false;

            requestedCigaretteIndex = Random.Range(0, CigaretteBrandNames.Length);
            playerHeldCigaretteIndex = -1;
            hasCigaretteOrder = true;
            cigaretteRemainingSeconds = DailyEventRules.ComputeEffectiveTimeLimitSeconds(cigaretteOrderLimitSeconds, isAuditorActive);

            Vector3 customerPos = SampleNavMeshOrFallback(new Vector3(-5.25f, 0f, -1.55f));
            cigaretteCustomerObj = BuildDemoNpcVisual(
                "Demo_CigaretteCustomer",
                customerPos,
                CigaretteBrandColors[requestedCigaretteIndex],
                new Color(0.95f, 0.85f, 0.65f, 1f));
            cigaretteCustomerObj.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
            AttachInteractCollider(cigaretteCustomerObj, DailyEventInteractKind.CigaretteCustomer, 0, new Vector3(0.95f, 1.85f, 0.95f), new Vector3(0f, 0.9f, 0f));

            string brand = CigaretteBrandNames[requestedCigaretteIndex];
            uiController?.AudioPlayer?.PlaySfx(StoreSfxId.StoreDoorChime);
            NotifyFeedback(
                CommandFeedbackKind.Info,
                "CIGARETTE_ORDER",
                $"[3일차 담배 이벤트] 손님이 '{brand}' 담배를 요청했습니다! 카운터 옆 [{brand}] 큐브 [E] 집기 → 손님 [E] 전달 ({Mathf.CeilToInt(cigaretteRemainingSeconds)}초)");
            return true;
        }

        private void TickCigaretteOrder(float dt)
        {
            if (!hasCigaretteOrder) return;

            cigaretteRemainingSeconds -= dt;
            if (cigaretteRemainingSeconds > 0f) return;

            string brand = requestedCigaretteIndex >= 0 && requestedCigaretteIndex < CigaretteBrandNames.Length
                ? CigaretteBrandNames[requestedCigaretteIndex]
                : "담배";
            int penalty = ApplyEventPenalty(cigaretteFailPenaltyWon);
            ClearCigaretteOrder();

            uiController?.AudioPlayer?.PlaySfx(StoreSfxId.ReactionComplain);
            NotifyFeedback(
                CommandFeedbackKind.SystemOrMoveError,
                "CIGARETTE_TIMEOUT",
                $"[담배 판매 실패] '{brand}' 응대 시간 초과! 손님이 그냥 나갔습니다. (매출 -{penalty:N0}원)");
        }

        private void ClearCigaretteOrder()
        {
            hasCigaretteOrder = false;
            requestedCigaretteIndex = -1;
            playerHeldCigaretteIndex = -1;
            cigaretteRemainingSeconds = 0f;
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
            ClearCigaretteOrder();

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

            int id = nextEntityId++;
            Vector3 spawnPos = SampleNavMeshOrFallback(ResolveDoorInsidePosition());
            GameObject npcRoot = SpawnAnimatedEventCustomer($"Demo_DiningCustomer_{id}", spawnPos, out NpcCharacterAnimation anim);

            Vector3[] pathCorners = ComputeNavPathCorners(spawnPos, chosen.ApproachPos);
            float eatSeconds = Mathf.Max(2.5f, diningEatDurationSeconds);

            activeDiningCustomers.Add(new ActiveDiningCustomer
            {
                Id = id,
                Seat = chosen,
                Phase = DiningCustomerPhase.WalkingToSeat,
                PhaseTimer = 0f,
                EatDuration = eatSeconds,
                NpcRoot = npcRoot,
                Animation = anim,
                MealRoot = null,
                PathCorners = pathCorners,
                PathCornerIndex = 0,
                SeatHeightAligned = false
            });

            anim?.Show(NpcAnimationState.Walk);

            NotifyFeedback(
                CommandFeedbackKind.Info,
                "DINING_CUSTOMER",
                $"[4일차 취식 손님] 손님이 취식 테이블 {chosen.Index + 1}번 자리로 이동해 식사를 시작합니다.");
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
            const float SitDownDuration = 1.15f;

            for (int i = activeDiningCustomers.Count - 1; i >= 0; i--)
            {
                ActiveDiningCustomer diner = activeDiningCustomers[i];
                if (diner.NpcRoot == null)
                {
                    if (diner.MealRoot != null) Destroy(diner.MealRoot);
                    activeDiningCustomers.RemoveAt(i);
                    continue;
                }

                diner.PhaseTimer += dt;

                switch (diner.Phase)
                {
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

                            diner.MealRoot = BuildDiningMealVisual(diner.Id, diner.Seat.TableFoodPos, diner.Seat.FacingDir);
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

                        // 테이블 위 음식을 바라보며 취식하는 연출
                        Vector3 eatLook = diner.Seat.TableFoodPos + new Vector3(0f, 0.06f + Mathf.Sin(diner.PhaseTimer * 3.8f) * 0.05f, 0f);
                        diner.Animation?.Show(NpcAnimationState.Seated, eatLook);

                        if (diner.PhaseTimer >= diner.EatDuration)
                        {
                            if (diner.MealRoot != null)
                            {
                                Destroy(diner.MealRoot);
                                diner.MealRoot = null;
                            }

                            // 취식 완료 직후 해당 자리 갈색 테이블 상판 위에 정확히 쓰레기 남김
                            SpawnDiningTrashAtSeat(diner.Seat);

                            Vector3 exitStart = new Vector3(diner.Seat.ApproachPos.x, 0f, diner.Seat.ApproachPos.z);
                            diner.NpcRoot.transform.position = exitStart;
                            Vector3 exitPos = SampleNavMeshOrFallback(ResolveDoorInsidePosition());
                            diner.PathCorners = ComputeNavPathCorners(exitStart, exitPos);
                            diner.PathCornerIndex = 0;
                            diner.Phase = DiningCustomerPhase.Leaving;
                            diner.PhaseTimer = 0f;
                            diner.Animation?.Show(NpcAnimationState.Walk);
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

        private GameObject BuildDiningMealVisual(int dinerId, Vector3 tableSurfacePos, Vector3 facingDir)
        {
            GameObject root = new GameObject($"Demo_DiningMeal_{dinerId}");
            root.transform.SetParent(propsRoot, false);
            root.transform.position = tableSurfacePos;
            if (facingDir.sqrMagnitude > 0.001f)
            {
                root.transform.rotation = Quaternion.LookRotation(facingDir, Vector3.up);
            }

            Material ramenCupMat = CreateLitMaterial(new Color(0.94f, 0.30f, 0.20f, 1f));
            Material ramenLidMat = CreateLitMaterial(new Color(0.98f, 0.96f, 0.90f, 1f));
            Material drinkMat = CreateLitMaterial(new Color(0.24f, 0.64f, 0.92f, 1f));
            Material woodMat = CreateLitMaterial(new Color(0.84f, 0.72f, 0.48f, 1f));

            // 컵라면(바닥 y=0에 밀착) + 음료수 캔 + 젓가락
            CreateVisualPart("RamenCup", root.transform, new Vector3(0f, 0.065f, 0f), new Vector3(0.13f, 0.13f, 0.13f), ramenCupMat);
            CreateVisualPart("RamenRim", root.transform, new Vector3(0f, 0.135f, 0f), new Vector3(0.145f, 0.015f, 0.145f), ramenLidMat);
            CreateVisualPart("DrinkCan", root.transform, new Vector3(0.15f, 0.07f, 0.03f), new Vector3(0.07f, 0.14f, 0.07f), drinkMat);
            CreateVisualPart("Chopsticks", root.transform, new Vector3(-0.12f, 0.01f, 0.01f), new Vector3(0.02f, 0.012f, 0.21f), woodMat);
            return root;
        }

        private bool SpawnDiningTrashAtSeat(DiningSeatSlot seat)
        {
            if (activeTrashes.Count >= 3) return false;

            // 갈색 취식 테이블 상판(Wall_Table.bounds.max.y) 위에 정확히 밀착 배치
            Vector3 pos = seat.TableFoodPos;
            int id = nextEntityId++;
            GameObject root = new GameObject($"Demo_DiningTrash_{id}");
            root.transform.SetParent(propsRoot, false);
            root.transform.position = pos;
            if (seat.FacingDir.sqrMagnitude > 0.001f)
            {
                root.transform.rotation = Quaternion.LookRotation(seat.FacingDir, Vector3.up);
            }

            Material cupMat = CreateLitMaterial(new Color(0.92f, 0.90f, 0.82f, 1f));
            Material boxMat = CreateLitMaterial(new Color(0.22f, 0.72f, 0.34f, 1f));
            Material wrapperMat = CreateLitMaterial(new Color(0.88f, 0.36f, 0.22f, 1f));
            Material warnMat = CreateLitMaterial(new Color(0.96f, 0.76f, 0.14f, 1f));

            // 모든 쓰레기 파츠가 테이블 상판(localY=0) 위에 정확히 닿도록 halfHeight로 배치
            CreateVisualPartWithRotation("EmptyCup", root.transform, new Vector3(-0.11f, 0.055f, 0.02f), Quaternion.Euler(0f, 22f, 82f), new Vector3(0.10f, 0.15f, 0.10f), cupMat);
            CreateVisualPartWithRotation("BentoTray", root.transform, new Vector3(0.08f, 0.035f, -0.02f), Quaternion.Euler(0f, -14f, 0f), new Vector3(0.22f, 0.07f, 0.17f), boxMat);
            CreateVisualPartWithRotation("CrumpledWrapper", root.transform, new Vector3(-0.02f, 0.022f, 0.09f), Quaternion.Euler(12f, 38f, 8f), new Vector3(0.09f, 0.044f, 0.07f), wrapperMat);
            CreateVisualPartWithRotation("TrashMarker", root.transform, new Vector3(0f, 0.24f, 0f), Quaternion.Euler(0f, 45f, 0f), new Vector3(0.09f, 0.09f, 0.09f), warnMat);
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
                int penalty = ApplyEventPenalty(trashPenaltyWon);
                uiController?.AudioPlayer?.PlaySfx(StoreSfxId.ReactionComplain);
                NotifyFeedback(
                    CommandFeedbackKind.SystemOrMoveError,
                    "TRASH_PENALTY",
                    $"[취식 쓰레기 방치] 테이블 쓰레기 미처리로 매출 -{penalty:N0}원 차감!");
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
        // Day 4-B: Troublemaker #1 (Messy Shelf Event)
        // =========================================================================

        private bool SpawnMessyShelfEvent()
        {
            if (activeMessyShelves.Count >= 3) return false;

            (string objName, string label, Vector3 fallback)[] shelfCandidates =
            {
                ("Snack_Shelf", "스낵 매대", new Vector3(-3.25f, 0f, 2.35f)),
                ("Ramen_Shelf", "라면 매대", new Vector3(-0.75f, 0f, 2.35f)),
                ("DailyGoods_Shelf", "생활용품 매대", new Vector3(1.75f, 0f, 2.35f))
            };

            var picked = shelfCandidates[Random.Range(0, shelfCandidates.Length)];
            Vector3 shelfPos = ResolveShelfAislePosition(picked.objName, picked.fallback);

            int id = nextEntityId++;
            GameObject root = new GameObject($"Demo_MessyShelf_{id}");
            root.transform.SetParent(propsRoot, false);
            root.transform.position = shelfPos;

            Material boxMatA = CreateLitMaterial(new Color(0.95f, 0.45f, 0.14f, 1f));
            Material boxMatB = CreateLitMaterial(new Color(0.76f, 0.24f, 0.88f, 1f));
            Material boxMatC = CreateLitMaterial(new Color(0.95f, 0.82f, 0.18f, 1f));

            Vector3[] scatterOffsets =
            {
                new Vector3(-0.42f, 0.10f, 0.18f),
                new Vector3(0.36f, 0.09f, -0.20f),
                new Vector3(-0.10f, 0.11f, -0.32f),
                new Vector3(0.18f, 0.08f, 0.28f),
                new Vector3(0.02f, 0.10f, 0.02f)
            };

            for (int i = 0; i < scatterOffsets.Length; i++)
            {
                Material mat = i % 3 == 0 ? boxMatA : (i % 3 == 1 ? boxMatB : boxMatC);
                GameObject box = CreateVisualPart(
                    $"ScatteredItem_{i}",
                    root.transform,
                    scatterOffsets[i],
                    new Vector3(0.24f, 0.18f, 0.22f),
                    mat);
                box.transform.localRotation = Quaternion.Euler(Random.Range(-18f, 18f), Random.Range(0f, 360f), Random.Range(-22f, 22f));
            }

            AttachInteractCollider(root, DailyEventInteractKind.MessyShelf, id, new Vector3(1.45f, 0.65f, 1.45f), new Vector3(0f, 0.25f, 0f));

            // Show troublemaker briefly near the mess before running off
            if (troublemakerNpcObj != null) Destroy(troublemakerNpcObj);
            troublemakerNpcObj = BuildDemoNpcVisual(
                "Demo_Troublemaker_NPC",
                SampleNavMeshOrFallback(shelfPos + new Vector3(0.6f, 0f, 0.4f)),
                new Color(0.58f, 0.16f, 0.72f, 1f),
                new Color(0.95f, 0.65f, 0.20f, 1f));
            troublemakerDespawnTimer = 4.5f;

            float grace = DailyEventRules.ComputeEffectiveTimeLimitSeconds(messyShelfGraceSeconds, isAuditorActive);
            activeMessyShelves.Add(new ActiveMessyShelf
            {
                Id = id,
                ShelfLabel = picked.label,
                Position = shelfPos,
                Root = root,
                AgeSeconds = 0f,
                NextPenaltyAt = grace
            });

            uiController?.AudioPlayer?.PlaySfx(StoreSfxId.ReactionComplain);
            NotifyFeedback(
                CommandFeedbackKind.SystemOrMoveError,
                "MESSY_SHELF",
                $"[4일차 진상 손님] 진상 손님이 {picked.label} 물건을 바닥에 어질러 놓았습니다! 가서 [E] 정리하거나 알바에게 '청소해' 지시 ({Mathf.CeilToInt(grace)}초)");
            return true;
        }

        private void TickMessyShelves(float dt)
        {
            if (troublemakerNpcObj != null)
            {
                troublemakerDespawnTimer -= dt;
                Vector3 doorPos = ResolveDoorInsidePosition() + new Vector3(0f, 0f, 1.6f);
                troublemakerNpcObj.transform.position = Vector3.MoveTowards(troublemakerNpcObj.transform.position, doorPos, 2.2f * dt);
                if (troublemakerDespawnTimer <= 0f)
                {
                    Destroy(troublemakerNpcObj);
                    troublemakerNpcObj = null;
                }
            }

            float interval = DailyEventRules.ComputeEffectiveTimeLimitSeconds(messyShelfPenaltyIntervalSeconds, isAuditorActive);
            for (int i = 0; i < activeMessyShelves.Count; i++)
            {
                ActiveMessyShelf mess = activeMessyShelves[i];
                mess.AgeSeconds += dt;
                if (mess.AgeSeconds < mess.NextPenaltyAt) continue;

                mess.NextPenaltyAt += interval;
                int penalty = ApplyEventPenalty(messyShelfPenaltyWon);
                uiController?.AudioPlayer?.PlaySfx(StoreSfxId.ReactionComplain);
                NotifyFeedback(
                    CommandFeedbackKind.SystemOrMoveError,
                    "MESSY_SHELF_PENALTY",
                    $"[매대 난장판 방치] {mess.ShelfLabel} 미정리로 매출 -{penalty:N0}원 차감!");
            }
        }

        private bool RemoveMessyShelf(int id, bool byEmployee)
        {
            for (int i = 0; i < activeMessyShelves.Count; i++)
            {
                if (activeMessyShelves[i].Id != id) continue;
                string label = activeMessyShelves[i].ShelfLabel;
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
            if (floodLevel01 < 0.12f)
            {
                floodLevel01 = 0.12f;
            }

            uiController?.SetWeatherRainOverride(true);
            UpdateFloodPlaneVisual();
            NotifyFeedback(
                CommandFeedbackKind.SystemOrMoveError,
                "RAIN_FLOOD",
                "[5일차 폭우·침수] 갑작스러운 폭우로 바닥에 물이 차오릅니다! 출입문 근처 배수구에서 [E]로 물을 빼세요!");
            return true;
        }

        private void TickRainAndFlooding(float dt)
        {
            if (isRainStormActive)
            {
                rainStormRemainingSeconds -= dt;
                float riseMult = isAuditorActive ? DailyEventRules.AuditorFloodRiseMultiplier : 1.0f;
                floodLevel01 = Mathf.Clamp01(floodLevel01 + floodRisePerSecond * riseMult * dt);
                UpdateFloodPlaneVisual();

                if (rainStormRemainingSeconds <= 0f)
                {
                    isRainStormActive = false;
                    uiController?.SetWeatherRainOverride(false);
                    NotifyFeedback(
                        CommandFeedbackKind.Info,
                        "RAIN_ENDED",
                        "[폭우 종료] 비가 그쳤습니다. 바닥에 고인 물이 남아있다면 배수구에서 마저 빼주세요.");
                }
            }
            else if (floodLevel01 > 0f)
            {
                // 비가 그친 뒤 아주 천천히 자연 배수되되, 직접 배수하면 즉시 해결
                floodLevel01 = Mathf.Max(0f, floodLevel01 - 0.008f * dt);
                UpdateFloodPlaneVisual();
            }

            EvaluateFloodCustomerBlock();

            if (customersBlockedByFlood)
            {
                floodPenaltyTickTimer += dt;
                float tickInterval = DailyEventRules.ComputeEffectiveTimeLimitSeconds(9f, isAuditorActive);
                if (floodPenaltyTickTimer >= tickInterval)
                {
                    floodPenaltyTickTimer = 0f;
                    int penalty = ApplyEventPenalty(floodPenaltyWon);
                    NotifyFeedback(
                        CommandFeedbackKind.SystemOrMoveError,
                        "FLOOD_PENALTY",
                        $"[침수 영업 중단] 수위 {Mathf.RoundToInt(floodLevel01 * 100f)}%! 손님이 들어오지 못해 매출 -{penalty:N0}원 손실!");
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
            if (floodLevel01 <= 0.01f && !isRainStormActive)
            {
                if (!byEmployee)
                {
                    NotifyFeedback(CommandFeedbackKind.Info, "DRAIN_DRY", "[배수구] 현재 바닥에 뺄 물이 없습니다.", playSfx: false);
                }
                return false;
            }

            float drainAmount = byEmployee ? Mathf.Max(floodDrainPerInteract, 0.55f) : floodDrainPerInteract;
            floodLevel01 = Mathf.Max(0f, floodLevel01 - drainAmount);
            UpdateFloodPlaneVisual();
            EvaluateFloodCustomerBlock();
            uiController?.AudioPlayer?.PlaySfx(StoreSfxId.WorkTaskComplete);

            string actor = byEmployee ? "알바 배수 완료" : "점장 배수 완료";
            NotifyFeedback(
                CommandFeedbackKind.Accepted,
                "DRAIN_DONE",
                $"[{actor}] 배수구로 물을 빼냈습니다! (현재 수위 {Mathf.RoundToInt(floodLevel01 * 100f)}%)");
            return true;
        }

        public Vector3 GetFloorDrainPosition()
        {
            EnsureStaticPropsCreated();
            return floorDrainPos;
        }

        private void UpdateFloodPlaneVisual()
        {
            if (floodPlaneObj == null) return;
            bool visible = floodLevel01 > 0.01f;
            if (floodPlaneObj.activeSelf != visible)
            {
                floodPlaneObj.SetActive(visible);
            }

            if (visible)
            {
                Vector3 pos = floodPlaneObj.transform.position;
                pos.y = Mathf.Lerp(0.01f, 0.34f, floodLevel01);
                floodPlaneObj.transform.position = pos;
            }
        }

        // =========================================================================
        // Day 6-A: Shoplifter Event
        // =========================================================================

        private bool SpawnShoplifterEvent()
        {
            if (hasShoplifter) return false;

            hasShoplifter = true;
            shoplifterRemainingSeconds = DailyEventRules.ComputeEffectiveTimeLimitSeconds(shoplifterLimitSeconds, isAuditorActive);

            Vector3 startPos = SampleNavMeshOrFallback(new Vector3(-1.2f, 0f, 1.9f));
            shoplifterEscapeTarget = ResolveDoorInsidePosition() + new Vector3(0f, 0f, 0.8f);
            shoplifterObj = BuildDemoNpcVisual(
                "Demo_Shoplifter_NPC",
                startPos,
                new Color(0.14f, 0.14f, 0.16f, 1f),
                new Color(0.95f, 0.14f, 0.16f, 1f),
                addWarningBeacon: true);
            AttachInteractCollider(shoplifterObj, DailyEventInteractKind.Shoplifter, 0, new Vector3(1.1f, 1.9f, 1.1f), new Vector3(0f, 0.9f, 0f));

            uiController?.AudioPlayer?.PlaySfx(StoreSfxId.ReactionRefuseOrCrisis);
            NotifyFeedback(
                CommandFeedbackKind.SystemOrMoveError,
                "SHOPLIFTER_ALERT",
                $"[6일차 도둑 경보!] 도둑이 물건을 훔쳐 달아나고 있습니다! {Mathf.CeilToInt(shoplifterRemainingSeconds)}초 안에 도둑 [E] 검거 또는 알바에게 '도둑 잡아' 지시!");
            return true;
        }

        private void TickShoplifter(float dt)
        {
            if (!hasShoplifter) return;

            shoplifterRemainingSeconds -= dt;
            if (shoplifterObj != null)
            {
                float speed = Vector3.Distance(shoplifterObj.transform.position, shoplifterEscapeTarget) /
                              Mathf.Max(1.0f, shoplifterRemainingSeconds + 0.5f);
                shoplifterObj.transform.position = Vector3.MoveTowards(
                    shoplifterObj.transform.position,
                    shoplifterEscapeTarget,
                    Mathf.Clamp(speed, 0.35f, 1.3f) * dt);

                Vector3 dir = shoplifterEscapeTarget - shoplifterObj.transform.position;
                dir.y = 0f;
                if (dir.sqrMagnitude > 0.01f)
                {
                    shoplifterObj.transform.rotation = Quaternion.LookRotation(dir.normalized, Vector3.up);
                }
            }

            if (shoplifterRemainingSeconds > 0f) return;

            int penalty = ApplyEventPenalty(shoplifterEscapePenaltyWon);
            ClearShoplifter();
            uiController?.AudioPlayer?.PlaySfx(StoreSfxId.ReactionRefuseOrCrisis);
            NotifyFeedback(
                CommandFeedbackKind.SystemOrMoveError,
                "SHOPLIFTER_ESCAPED",
                $"[도둑 도주!] 도둑을 놓쳤습니다! 도난 피해로 매출 -{penalty:N0}원 손실!");
        }

        public bool TryCatchShoplifter(bool byEmployee)
        {
            if (!hasShoplifter) return false;
            ClearShoplifter();
            uiController?.AudioPlayer?.PlaySfx(StoreSfxId.WorkTaskComplete);
            NotifyFeedback(
                CommandFeedbackKind.Accepted,
                "SHOPLIFTER_CAUGHT",
                byEmployee
                    ? "[알바 검거 성공!] 알바가 도둑을 붙잡아 물건을 되찾았습니다!"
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
            hasShoplifter = false;
            shoplifterRemainingSeconds = 0f;
            if (shoplifterObj != null)
            {
                Destroy(shoplifterObj);
                shoplifterObj = null;
            }
        }

        // =========================================================================
        // Day 6-B: Arsonist Event (Phone Police Call -> Game Over Ending on Fail)
        // =========================================================================

        private bool SpawnArsonistEvent()
        {
            if (hasArsonist) return false;

            hasArsonist = true;
            arsonistRemainingSeconds = DailyEventRules.ComputeEffectiveTimeLimitSeconds(arsonistLimitSeconds, isAuditorActive);

            Vector3 spawnPos = SampleNavMeshOrFallback(ResolveDoorInsidePosition() + new Vector3(-0.6f, 0f, -0.5f));
            arsonistObj = BuildDemoNpcVisual(
                "Demo_Arsonist_NPC",
                spawnPos,
                new Color(0.88f, 0.28f, 0.06f, 1f),
                new Color(1.00f, 0.72f, 0.12f, 1f),
                addWarningBeacon: true);

            uiController?.AudioPlayer?.PlaySfx(StoreSfxId.ReactionRefuseOrCrisis);
            NotifyFeedback(
                CommandFeedbackKind.SystemOrMoveError,
                "ARSONIST_ALERT",
                $"[6일차 긴급! 방화범 침입] {Mathf.CeilToInt(arsonistRemainingSeconds)}초 안에 카운터 빨간 전화기 [E] 또는 알바에게 '신고해/경찰 불러' 지시! 실패 시 방화범 엔딩!");
            return true;
        }

        private void TickArsonist(float dt)
        {
            if (emergencyPhoneBeaconRenderer != null)
            {
                bool pulse = hasArsonist && (Mathf.FloorToInt(Time.unscaledTime * 6f) % 2 == 0);
                emergencyPhoneBeaconRenderer.enabled = pulse;
            }

            if (!hasArsonist) return;

            arsonistRemainingSeconds -= dt;
            if (arsonistObj != null)
            {
                arsonistObj.transform.Rotate(0f, 95f * dt, 0f);
            }

            if (arsonistRemainingSeconds > 0f) return;

            ClearArsonist();
            uiController?.TriggerSpecialEnding(StoreEndingType.BadEnding3_Arsonist);
        }

        public bool TryCallPoliceForArsonistByEmployee()
        {
            return CallPoliceForArsonist(byEmployee: true);
        }

        public Vector3 GetEmergencyPhoneEmployeePosition()
        {
            EnsureStaticPropsCreated();
            Vector3 desired = emergencyPhoneObj != null
                ? new Vector3(emergencyPhoneObj.transform.position.x, 0f, emergencyPhoneObj.transform.position.z - 0.65f)
                : new Vector3(-5.62f, 0f, -3.05f);
            return SampleNavMeshOrFallback(desired);
        }

        public Vector3 GetCigaretteEmployeePosition()
        {
            EnsureStaticPropsCreated();
            Vector3 desired = cigarettePackObjects[1] != null
                ? new Vector3(cigarettePackObjects[1].transform.position.x, 0f, cigarettePackObjects[1].transform.position.z - 0.65f)
                : new Vector3(-5.10f, 0f, -3.05f);
            return SampleNavMeshOrFallback(desired);
        }

        private bool CallPoliceForArsonist(bool byEmployee = false)
        {
            if (!hasArsonist)
            {
                if (!byEmployee)
                {
                    NotifyFeedback(CommandFeedbackKind.Info, "PHONE_IDLE", "[긴급 전화기] 현재 신고할 방화범이 없습니다.", playSfx: false);
                }
                return false;
            }

            ClearArsonist();
            uiController?.AudioPlayer?.PlaySfx(StoreSfxId.WorkTaskComplete);
            NotifyFeedback(
                CommandFeedbackKind.Accepted,
                "POLICE_CALLED",
                byEmployee
                    ? "[알바 112 신고 완료!] 알바가 긴급 전화로 신고해 경찰이 방화범을 즉시 연행했습니다!"
                    : "[경찰 출동 완료!] 112 신고 성공! 경찰이 방화범을 즉시 연행했습니다!");
            return true;
        }

        private void ClearArsonist()
        {
            hasArsonist = false;
            arsonistRemainingSeconds = 0f;
            if (arsonistObj != null)
            {
                Destroy(arsonistObj);
                arsonistObj = null;
            }
            if (emergencyPhoneBeaconRenderer != null)
            {
                emergencyPhoneBeaconRenderer.enabled = false;
            }
        }

        // =========================================================================
        // Day 7: HQ Auditor Patrol
        // =========================================================================

        private void TickHqAuditor(float dt)
        {
            if (!isAuditorActive || auditorObj == null) return;

            Vector3 target = SampleNavMeshOrFallback(auditorPatrolPoints[auditorWaypointIndex]);
            Vector3 current = auditorObj.transform.position;
            Vector3 next = Vector3.MoveTowards(current, target, 1.25f * dt);
            auditorObj.transform.position = next;

            Vector3 dir = target - current;
            dir.y = 0f;
            if (dir.sqrMagnitude > 0.005f)
            {
                auditorObj.transform.rotation = Quaternion.RotateTowards(
                    auditorObj.transform.rotation,
                    Quaternion.LookRotation(dir.normalized, Vector3.up),
                    240f * dt);
            }

            if ((target - next).sqrMagnitude < 0.09f)
            {
                auditorWaypointIndex = (auditorWaypointIndex + 1) % auditorPatrolPoints.Length;
            }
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
                if (marker != null && marker.gameObject.activeInHierarchy && hits[i].distance < bestDist)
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
                        : $"[담배 손님]  '{reqBrand}' 요청 중 ({Mathf.CeilToInt(cigaretteRemainingSeconds)}초) · 카운터 옆 담배를 [E]로 집어오세요";
                    return true;

                case DailyEventInteractKind.DiningTrash:
                    prompt = "[E]  취식 테이블 쓰레기 정리하기";
                    return true;

                case DailyEventInteractKind.MessyShelf:
                    prompt = "[E]  어질러진 매대 다시 정리하기";
                    return true;

                case DailyEventInteractKind.FloorDrain:
                    prompt = floodLevel01 > 0.01f || isRainStormActive
                        ? $"[E]  배수구 물 빼기 (현재 침수 수위 {Mathf.RoundToInt(floodLevel01 * 100f)}%)"
                        : "[배수구]  현재 침수 없음 (5일차 폭우 시 사용)";
                    return true;

                case DailyEventInteractKind.Shoplifter:
                    if (!hasShoplifter) return false;
                    prompt = $"[E]  도둑 검거하기! (남은 시간 {Mathf.CeilToInt(shoplifterRemainingSeconds)}초)";
                    return true;

                case DailyEventInteractKind.EmergencyPhone:
                    prompt = hasArsonist
                        ? $"[E]  긴급 112 경찰 호출! (방화범 남은 시간 {Mathf.CeilToInt(arsonistRemainingSeconds)}초)"
                        : "[긴급 전화기]  6일차 방화범 침입 시 [E] 경찰 호출";
                    return true;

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
                            $"[담배 손님] 먼저 카운터 옆에서 '{CigaretteBrandNames[requestedCigaretteIndex]}'을(를) [E]로 집어주세요!");
                        return false;
                    }
                    CompleteCigaretteSale(byEmployee: false);
                    return true;

                case DailyEventInteractKind.DiningTrash:
                    return RemoveDiningTrash(subId, byEmployee: false);

                case DailyEventInteractKind.MessyShelf:
                    return RemoveMessyShelf(subId, byEmployee: false);

                case DailyEventInteractKind.FloorDrain:
                    return DrainFloodWater(byEmployee: false);

                case DailyEventInteractKind.Shoplifter:
                    return TryCatchShoplifter(byEmployee: false);

                case DailyEventInteractKind.EmergencyPhone:
                    return CallPoliceForArsonist();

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

            // 1. Day 3 Cigarette Rack (3 colored packs right on counter right edge)
            for (int i = 0; i < 3; i++)
            {
                GameObject pack = new GameObject($"Counter_CigarettePack_{i}");
                pack.transform.SetParent(propsRoot, false);
                pack.transform.position = new Vector3(-4.72f + i * 0.24f, 1.045f, -2.40f);

                Material packMat = CreateLitMaterial(CigaretteBrandColors[i]);
                Material capMat = CreateLitMaterial(Color.white);
                CreateVisualPart("PackBody", pack.transform, new Vector3(0f, 0.08f, 0f), new Vector3(0.14f, 0.16f, 0.09f), packMat);
                CreateVisualPart("PackCap", pack.transform, new Vector3(0f, 0.17f, 0f), new Vector3(0.142f, 0.03f, 0.092f), capMat);
                AttachInteractCollider(pack, DailyEventInteractKind.CigarettePack, i, new Vector3(0.22f, 0.28f, 0.22f), new Vector3(0f, 0.12f, 0f));
                cigarettePackObjects[i] = pack;
            }

            // 2. Day 5 Floor Drain (near entrance) + Rising Translucent Water Plane
            floorDrainPos = SampleNavMeshOrFallback(ResolveDoorInsidePosition());
            floorDrainObj = new GameObject("Floor_DrainGrate");
            floorDrainObj.transform.SetParent(propsRoot, false);
            floorDrainObj.transform.position = new Vector3(floorDrainPos.x, 0.01f, floorDrainPos.z);

            Material drainSteelMat = CreateLitMaterial(new Color(0.24f, 0.28f, 0.34f, 1f));
            Material drainWarnMat = CreateLitMaterial(new Color(0.95f, 0.78f, 0.12f, 1f));
            CreateVisualPart("DrainFrame", floorDrainObj.transform, new Vector3(0f, 0.01f, 0f), new Vector3(0.86f, 0.02f, 0.86f), drainWarnMat);
            CreateVisualPart("DrainGrate", floorDrainObj.transform, new Vector3(0f, 0.022f, 0f), new Vector3(0.74f, 0.02f, 0.74f), drainSteelMat);
            AttachInteractCollider(floorDrainObj, DailyEventInteractKind.FloorDrain, 0, new Vector3(1.1f, 0.45f, 1.1f), new Vector3(0f, 0.2f, 0f));

            floodPlaneObj = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floodPlaneObj.name = "Floor_FloodWaterPlane";
            floodPlaneObj.transform.SetParent(propsRoot, false);
            Collider floodCol = floodPlaneObj.GetComponent<Collider>();
            if (floodCol != null) Destroy(floodCol);
            Bounds floorBounds = ResolveStoreFloorBounds();
            floodPlaneObj.transform.position = new Vector3(floorBounds.center.x, 0.02f, floorBounds.center.z);
            floodPlaneObj.transform.localScale = new Vector3(Mathf.Max(12f, floorBounds.size.x - 0.3f), 0.02f, Mathf.Max(8f, floorBounds.size.z - 0.3f));
            Renderer floodRend = floodPlaneObj.GetComponent<Renderer>();
            if (floodRend != null)
            {
                floodRend.sharedMaterial = CreateTransparentWaterMaterial(new Color(0.14f, 0.56f, 0.92f, 0.46f));
                floodRend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            floodPlaneObj.SetActive(false);

            // 3. Day 6 Counter Emergency Phone (between monitor & manual)
            emergencyPhoneObj = new GameObject("Counter_EmergencyPhone");
            emergencyPhoneObj.transform.SetParent(propsRoot, false);
            emergencyPhoneObj.transform.position = new Vector3(-5.62f, 1.045f, -2.40f);

            Material phoneRedMat = CreateLitMaterial(new Color(0.85f, 0.12f, 0.14f, 1f));
            Material phoneDarkMat = CreateLitMaterial(new Color(0.16f, 0.16f, 0.20f, 1f));
            Material beaconMat = CreateLitMaterial(new Color(1.0f, 0.88f, 0.16f, 1f));
            CreateVisualPart("PhoneBase", emergencyPhoneObj.transform, new Vector3(0f, 0.05f, 0f), new Vector3(0.22f, 0.10f, 0.20f), phoneRedMat);
            CreateVisualPart("PhoneHandset", emergencyPhoneObj.transform, new Vector3(0f, 0.12f, 0f), new Vector3(0.26f, 0.05f, 0.08f), phoneDarkMat);
            GameObject beacon = CreateVisualPart("PhoneAlertBeacon", emergencyPhoneObj.transform, new Vector3(0f, 0.26f, 0f), new Vector3(0.12f, 0.12f, 0.12f), beaconMat);
            emergencyPhoneBeaconRenderer = beacon.GetComponent<Renderer>();
            if (emergencyPhoneBeaconRenderer != null) emergencyPhoneBeaconRenderer.enabled = false;
            AttachInteractCollider(emergencyPhoneObj, DailyEventInteractKind.EmergencyPhone, 0, new Vector3(0.36f, 0.36f, 0.36f), new Vector3(0f, 0.14f, 0f));

            RefreshStaticPropsVisibility();
        }

        private void RefreshStaticPropsVisibility()
        {
            bool showCigarettes = currentDay >= 3 || hasCigaretteOrder;
            for (int i = 0; i < cigarettePackObjects.Length; i++)
            {
                if (cigarettePackObjects[i] != null && cigarettePackObjects[i].activeSelf != showCigarettes)
                {
                    cigarettePackObjects[i].SetActive(showCigarettes);
                }
            }

            bool showDrain = currentDay >= 5 || isRainStormActive || floodLevel01 > 0.01f;
            if (floorDrainObj != null && floorDrainObj.activeSelf != showDrain)
            {
                floorDrainObj.SetActive(showDrain);
            }

            bool showPhone = currentDay >= 6 || hasArsonist;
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
            statusBuilder.Clear();
            bool urgent = false;

            if (isAuditorActive)
            {
                statusBuilder.Append("[감사관 점검중: 제한시간 0.6x · 패널티 1.5x]  ");
            }
            if (hasArsonist)
            {
                urgent = true;
                statusBuilder.Append($"[방화범! 전화기[E]/'신고해' {Mathf.CeilToInt(arsonistRemainingSeconds)}초]  ");
            }
            if (hasShoplifter)
            {
                urgent = true;
                statusBuilder.Append($"[도둑! [E]검거 {Mathf.CeilToInt(shoplifterRemainingSeconds)}초]  ");
            }
            if (isRainStormActive || floodLevel01 > 0.05f)
            {
                if (floodLevel01 >= floodCustomerEvictThreshold) urgent = true;
                statusBuilder.Append($"[침수 {Mathf.RoundToInt(floodLevel01 * 100f)}% (배수구[E])]  ");
            }
            if (hasCigaretteOrder)
            {
                string brand = CigaretteBrandNames[requestedCigaretteIndex];
                statusBuilder.Append($"[담배 '{brand}' {Mathf.CeilToInt(cigaretteRemainingSeconds)}초]  ");
            }
            int spills = cleanlinessController != null ? cleanlinessController.ActiveSpillCount : 0;
            if (spills > 0)
            {
                statusBuilder.Append($"[오염 {spills}곳]  ");
            }
            if (activeDiningCustomers.Count > 0)
            {
                int eatingOrWalking = 0;
                for (int i = 0; i < activeDiningCustomers.Count; i++)
                {
                    if (activeDiningCustomers[i].Phase != DiningCustomerPhase.Leaving) eatingOrWalking++;
                }
                if (eatingOrWalking > 0)
                {
                    statusBuilder.Append($"[취식 손님 {eatingOrWalking}명]  ");
                }
            }
            if (activeTrashes.Count > 0)
            {
                statusBuilder.Append($"[쓰레기 {activeTrashes.Count}곳]  ");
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

        private int ApplyEventPenalty(int baseWon)
        {
            int effective = DailyEventRules.ComputeEffectivePenaltyWon(baseWon, isAuditorActive);
            return inventoryManager != null ? inventoryManager.ApplyCleanlinessPenaltyWon(effective) : 0;
        }

        private void NotifyFeedback(CommandFeedbackKind kind, string code, string message, bool playSfx = true)
        {
            uiController?.PushCommandFeedback(
                new VoiceCommandFeedback(kind, string.Empty, code, message),
                playFeedbackSfx: playSfx);
        }

        private Vector3 ResolveDoorInsidePosition()
        {
            GameObject mapRoot = GameObject.Find("ConvenienceStore_Map");
            if (mapRoot != null)
            {
                Transform doorTr = mapRoot.transform.Find("Storefront/Door_Threshold");
                if (doorTr != null)
                {
                    return new Vector3(doorTr.position.x, 0f, doorTr.position.z - 1.15f);
                }
            }
            return new Vector3(5.2f, 0f, 3.8f);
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

        private GameObject SpawnAnimatedEventCustomer(string objName, Vector3 position, out NpcCharacterAnimation anim)
        {
            anim = null;
            NpcCharacterRoster roster = ResolveCharacterRoster();
            if (roster != null && roster.Count > 0)
            {
                GameObject root = new GameObject(objName);
                root.transform.SetParent(propsRoot, false);
                root.transform.position = position;

                anim = roster.ApplyRandom(root.transform, null);
                if (anim != null)
                {
                    foreach (Behaviour b in root.GetComponentsInChildren<Behaviour>(true))
                    {
                        if (b != null && b.GetType().Name == "PolyMorpher")
                        {
                            b.enabled = false;
                        }
                    }
                    return root;
                }

                Destroy(root);
            }

            return BuildDemoNpcVisual(
                objName,
                position,
                new Color(0.24f, 0.52f, 0.80f, 1f),
                new Color(0.95f, 0.82f, 0.68f, 1f));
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
            return NavMesh.SamplePosition(desired, out NavMeshHit hit, 2.5f, NavMesh.AllAreas)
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
                CreateVisualPart("AlertCube", root.transform, new Vector3(0f, 2.08f, 0f), new Vector3(0.22f, 0.22f, 0.22f), accentMat);
            }

            if (addClipboard)
            {
                CreateVisualPart("Clipboard", root.transform, new Vector3(0.24f, 1.12f, 0.32f), new Vector3(0.24f, 0.32f, 0.04f), accentMat);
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
            col.isTrigger = true;
            col.size = size;
            col.center = center;

            DailyEventInteractableMarker marker = target.GetComponent<DailyEventInteractableMarker>();
            if (marker == null) marker = target.AddComponent<DailyEventInteractableMarker>();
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
