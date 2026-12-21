using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using Result = OpenSourceTeam6.Customers.Unity.NpcStepResult;

namespace OpenSourceTeam6.Customers.Unity
{
    public enum ProductCategory { Drink, Snack, Ramen, Daily, IceCream, FreshFood, Cigarette }

    public enum CustomerQuestionResult { None, Directions, Unavailable, TimedOut }

    public readonly struct CheckoutWaitSnapshot
    {
        public readonly int CustomerId;
        public readonly int Position;
        public readonly float ElapsedSeconds;
        public readonly bool IsCheckingOut;

        public CheckoutWaitSnapshot(int customerId, int position, float elapsedSeconds, bool isCheckingOut)
        {
            CustomerId = customerId;
            Position = position;
            ElapsedSeconds = elapsedSeconds;
            IsCheckingOut = isCheckingOut;
        }
    }

    [DisallowMultipleComponent]
    public sealed class NpcPopulationController : MonoBehaviour
    {
        [Serializable]
        private struct DayPopulation
        {
            [Min(1)] public int day;
            [Min(0)] public int customers;
            [Min(0)] public int pedestrians;

            public DayPopulation(int day, int customers, int pedestrians)
            {
                this.day = day;
                this.customers = customers;
                this.pedestrians = pedestrians;
            }
        }

        private enum Role { Customer, Pedestrian }
        private enum ShoppingStyle { Direct, Deliberating, Indecisive, AskWhenMissing, LeaveWhenMissing, HesitateAndLeave, AskForLocation }
        private enum Step { Enter, Consider, Browse, Queue, Checkout, Sit, DisposeDiningWaste, Exit, Outside, WalkSidewalk }
        private enum DiningPlan { Unassigned, LeaveImmediately, LeaveWaste, DisposeWaste }

        private static readonly Step[] CustomerSequence =
        {
            Step.Enter, Step.Consider, Step.Browse, Step.Queue, Step.Checkout, Step.Sit,
            Step.DisposeDiningWaste, Step.Exit, Step.Outside
        };

        [Header("손님 취식 및 분리 배출")]
        [SerializeField] private Transform customerSeat;
        [SerializeField] private Transform customerSeatApproach;
        [SerializeField, Min(0f)] private float customerSeatedSeconds = 2f;
        [SerializeField] private bool enableDiningOutcomes;
        [SerializeField] private Vector2 customerDiningSeconds = new Vector2(3f, 6f);
        [SerializeField] private Transform customerDiningTable;
        [SerializeField] private Transform customerTrashAisleWaypoint;
        [SerializeField] private Transform customerTrashBinApproach;
        [SerializeField] private Transform customerTrashBinOpening;
        [SerializeField] private NpcDiningWasteBin customerWasteBin;
        [SerializeField] private GameObject customerDiningWastePrefab;
        [SerializeField, Range(0f, 1f)] private float customerDiningChance = 0.65f;
        [SerializeField, Range(0f, 1f)] private float customerDisposeWasteChance = 0.60f;
        private AgentRun seatedCustomer;
        private readonly List<GameObject> tableWaste = new List<GameObject>(6);

        private static readonly Step[] PedestrianSequence = { Step.WalkSidewalk };

        private sealed class AgentRun
        {
            public readonly NavMeshAgent Agent;
            public readonly Role Role;
            public readonly int Id;
            public readonly Step[] Sequence;
            public readonly Vector3 SidewalkDestination;
            public readonly NpcNavigation Navigation = new NpcNavigation();
            public readonly NpcCharacterAnimation Animation;
            public readonly bool IsRunner;
            public int GroupSize = 1;
            public int StepIndex;
            public float BrowseSeconds;
            public float SitSeconds;
            public float MealSeconds;
            public bool Sitting;
            public NpcAnimationState MealAnimation;
            public bool DiningStandUp;
            public DiningPlan Dining;
            public NpcDiningProp Meal;
            public NpcDiningProp Waste;
            public float TrashDisposalSeconds;
            public bool ReachedTrashAisle;
            public Vector3 WasteReleasePosition;
            public bool WasteReleased;
            public ShoppingStyle ShoppingStyle;
            public int ProductIndex = -1;
            public int AisleIndex;
            public float ConsiderSeconds;
            public float RequiredConsiderSeconds;
            public float ShelfWaitSeconds;
            public float ShelfWaitDuration;
            public int DesiredProductIndex = -1;
            public NpcSearchOrder SearchOrder;
            public bool SeekingHelp;
            public Transform PreferredQuestionTarget;
            public Transform QuestionTarget;
            public Vector3 QuestionTargetPosition;
            public Vector3 QuestionApproach;
            public float QuestionTravelSeconds;
            public bool QuestionAsked;
            public bool QuestionAnsweredUnavailable;
            public bool QuestionTimeoutPaused;
            public bool DebugForced;
            public bool DemoQuestion;
            public string WantedProductTag;
            public bool ConfirmedStockout;
            public bool QuestionTimedOut;
            public bool ConfirmedUnavailableAnswer;
            public float QuestionSeconds;
            public float FollowDirectionsAt;
            public Transform AnswerLocation;
            public ProductOption Product;
            public NpcCarriedProduct CarriedProduct;
            public int LastAisleIndex = -1;
            public Vector3? ConsiderLookTarget;
            public bool AtCheckoutCounter;
            public float CheckoutWaitSeconds;
            public float CheckoutStallSeconds;
            public float CheckoutPatienceSeconds;
            public bool CheckoutTimedOut;

            public AgentRun(NavMeshAgent agent, Role role, int id, Vector3 sidewalkDestination, bool isRunner)
            {
                Agent = agent;
                IsRunner = isRunner;
                Animation = agent.GetComponentInChildren<NpcCharacterAnimation>();
                Role = role;
                Id = id;
                SidewalkDestination = sidewalkDestination;
                Sequence = role == Role.Customer ? CustomerSequence : PedestrianSequence;
            }
        }

        [Serializable]
        private struct ProductOption
        {
            public ProductCategory category;
            public string productName;
            public Transform pickupLocation;
            public GameObject visualPrefab;
            public GameObject shelfItem;
            public bool unstocked;
            public Transform shelfLookTarget;
        }

        [Header("일차별 인원")]
        [SerializeField] private DayPopulation[] dayPopulations =
        {
            new DayPopulation(1, 2, 2),
            new DayPopulation(2, 3, 4),
            new DayPopulation(3, 4, 6)
        };

        [SerializeField, Range(1, 8)] private int maxPopulation = 8;
        [Header("테스트 프리팹")]
        [SerializeField] private GameObject customerPrefab;
        [SerializeField] private GameObject pedestrianPrefab;
        [SerializeField] private NpcCharacterRoster characterRoster;
        [SerializeField] private bool requireRosterCharacter;
        [SerializeField, Range(0f, 1f)] private float customerRunChance = 0.3f;
        [SerializeField, Range(0f, 1f)] private float pedestrianRunChance = 0.3f;
        [SerializeField] private GameObject productPrefab;
        [Header("판매 상품 후보")]
        [SerializeField] private ProductOption[] products =
        {
            new ProductOption { category = ProductCategory.Drink, productName = "P_RSG_WaterBottle" },
            new ProductOption { category = ProductCategory.Snack, productName = "Chocolate_Bar_1" },
            new ProductOption { category = ProductCategory.Ramen, productName = "SM_Cook_PhoBowl_Full_01" },
            new ProductOption { category = ProductCategory.Daily, productName = "SM_Cook_NapkinBox_01" },
            new ProductOption { category = ProductCategory.IceCream, productName = "Vanilla_Ice_Cream_1" },
            new ProductOption { category = ProductCategory.FreshFood, productName = "Hambuger" },
            new ProductOption { category = ProductCategory.Cigarette, productName = "CigPack" }
        };
        [Header("공용 보도 출입 구역")]
        [SerializeField] private Transform leftSidewalkZone;
        [SerializeField] private Transform rightSidewalkZone;
        [SerializeField] private Vector2 sidewalkZoneSize = new Vector2(4f, 4.8f);
        [Header("손님 동선")]
        [SerializeField] private Transform entrance;
        [SerializeField] private Transform[] browsingWaypoints = Array.Empty<Transform>();
        [SerializeField] private Transform shelf;
        [SerializeField] private Transform checkout;
        [SerializeField] private Transform checkoutLookTarget;
        [SerializeField] private Transform checkoutItemSpot;
        [SerializeField] private Transform[] queueSlots = Array.Empty<Transform>();
        [SerializeField] private Transform exit;
        [Header("상품 위치 질문 대상 (선택)")]
        [SerializeField] private Transform employeeQuestionTarget;
        [SerializeField] private Transform playerQuestionTarget;
        [SerializeField, Min(1f)] private float questionTimeout = 15f;
        [SerializeField] private string demoMissingProductName;
        [SerializeField] private bool showcasePurchaseAndQuestion;
        [Header("일행 손님")]
        [SerializeField, Range(0f, 1f), Tooltip("빈 자리가 두 명 이상일 때 2~4인 손님이 함께 방문할 확률입니다.")]
        private float customerGroupArrivalChance = 0.35f;
        [Header("테스트 시간")]
        [SerializeField, Min(0.25f)] private float spawnInterval = 1f;
        [SerializeField, Min(0)] private float browseDuration = 0.6f;
        [SerializeField, Min(0.5f)] private float hesitationMinSeconds = 2f;
        [SerializeField, Min(0.5f)] private float hesitationMaxSeconds = 4f;
        [SerializeField, Min(0.1f)] private float checkoutDuration = 3f;

        private readonly List<AgentRun> customers = new List<AgentRun>(8);
        private readonly List<AgentRun> pedestrians = new List<AgentRun>(8);
        private readonly NpcCheckoutQueue checkoutQueue = new NpcCheckoutQueue();
        private readonly Vector3[] arrivalPositions = new Vector3[MaxCustomerGroupSize];
        private readonly AgentRun[] arrivingCustomers = new AgentRun[MaxCustomerGroupSize];
        [Header("결제 연동")]
        [SerializeField] private bool waitForExternalCheckout;
        [Header("계산 대기 제한 시간")]
        [SerializeField] private bool enableCheckoutWaitTimeout = true;
        [SerializeField, Min(1f)] private float checkoutWaitMinSeconds = 11f;
        [SerializeField, Min(1f)] private float checkoutWaitMaxSeconds = 16f;
        private int pendingCheckoutId = -1;
        private string pendingCheckoutTag;
        private bool pendingCheckoutApproved;
        private bool pendingCheckoutProcessing;
        private float nextCustomerSpawn;
        private float customerArrivalIntervalFactor = 1f;
        private NpcSearchOrder shoppingStyles;
        private float nextPedestrianSpawn;
        private int nextId;
        private int nextCustomerGroupId;
        private int showcaseCustomers;
        private float customerSpeed = 1.9f;
        private float pedestrianSpeed = 1.7f;

        public const float MinimumMoveSpeed = 0.5f;
        public const float MaximumMoveSpeed = 3f;
        private const float MinimumCustomerRespawnDelay = 1f;
        private const float MaximumCustomerRespawnDelay = 5f;
        private const int MaxCustomerGroupSize = 4;
        private const float SpawnClearance = 1f;
        private const float MaxArrivalAgentRadius = 0.26f;
        private const float PartyMemberClearance = MaxArrivalAgentRadius * 2f + 0.13f;
        private const float GroupSpawnRadius = 2.75f;
        private const float RunnerSpeedMultiplier = 1.65f;
        private const float PickupAnimationSeconds = 0.85f;
        private const float QuestionAnimationSeconds = 0.9f;
        private const float DiningStandUpSeconds = 0.9f;
        private const float TrashDisposalDuration = 1.05f;
        private const float TrashReleaseProgress = 0.76f;
        private static readonly Vector3 CarriedWasteOffset = new Vector3(0.26f, 0.94f, 0.36f);
        private static readonly Vector3 HeldDrinkOffset = new Vector3(0.19f, 1.02f, 0.32f);

        public int Day { get; private set; } = 1;
        public int CustomerTarget { get; private set; }
        public int PedestrianTarget { get; private set; }
        public int ActiveCustomers => customers.Count;
        public int ActivePedestrians => pedestrians.Count;
        public int MaxPopulation => Mathf.Clamp(maxPopulation, 1, 8);
        public int MaxCustomers => Mathf.Min(MaxPopulation, queueSlots.Length);
        public int CompletedCustomers { get; private set; }
        public int CompletedPedestrians { get; private set; }
        public int SuccessfulMockCheckouts { get; private set; }
        public int CompletedSeatVisits { get; private set; }
        public int CompletedDiningDisposals { get; private set; }
        public int CompletedDirectPurchaseExits { get; private set; }
        public int ActiveDiningWasteCount
        {
            get
            {
                int count = 0;
                foreach (GameObject waste in tableWaste)
                    if (waste != null)
                        count++;
                return count;
            }
        }
        public int CompletedProductQuestions { get; private set; }
        public int SeatedCustomerId => seatedCustomer != null && seatedCustomer.Sitting ? seatedCustomer.Id : -1;
        public int RouteFailures { get; private set; }
        public bool IsPaused { get; private set; }
        public float CustomerSpeed => customerSpeed;
        public float PedestrianSpeed => pedestrianSpeed;
        public event Action<int, string, Transform> CustomerAskedForProduct;
        public event Action<int> CustomerEntered;
        public event Action<int, string, bool, CustomerQuestionResult> CustomerExited;
        public event Action<int> CustomerRemoved;
        public event Action<int, GameObject> CustomerLeftDiningWaste;
        public event Action<int, string, float> CustomerCheckoutTimedOut;

        public bool TryClearDiningWaste(GameObject waste)
        {
            if (waste == null)
                return false;

            int slot = tableWaste.IndexOf(waste);
            if (slot < 0)
                return false;

            tableWaste[slot] = null;
            NpcDiningProp.DestroyVisual(waste);
            return true;
        }

        public bool TryAnswerProductQuestion(int customerId, Transform productLocation)
        {
            AgentRun customer = FindPendingQuestion(customerId);
            if (customer == null || customer.DemoQuestion || productLocation == null) return false;
            customer.AnswerLocation = productLocation;
            CompletedProductQuestions++;
            return true;
        }

        public bool IsProductQuestionPending(int customerId) => FindPendingQuestion(customerId) != null;

        public Transform PlayerQuestionTarget => playerQuestionTarget;
        public Transform EmployeeQuestionTarget => employeeQuestionTarget;

        public void SetQuestionTargets(Transform playerTarget, Transform employeeTarget)
        {
            if (playerTarget != null) playerQuestionTarget = playerTarget;
            if (employeeTarget != null) employeeQuestionTarget = employeeTarget;
        }

        public void SetQuestionTimeout(float seconds)
        {
            questionTimeout = Mathf.Max(5f, seconds);
        }

        public bool TryGetPendingQuestionDetails(
            int customerId,
            out ProductCategory category,
            out string productName,
            out Transform customerTransform,
            out Transform respondent,
            out bool isInStock,
            out float remainingSeconds)
        {
            category = ProductCategory.Drink;
            productName = string.Empty;
            customerTransform = null;
            respondent = null;
            isInStock = false;
            remainingSeconds = 0f;

            AgentRun customer = FindPendingQuestion(customerId);
            if (customer == null || customer.Agent == null) return false;

            customerTransform = customer.Agent.transform;
            respondent = customer.QuestionTarget;
            remainingSeconds = Mathf.Max(0f, questionTimeout - customer.QuestionSeconds);

            if (!customer.DemoQuestion && products != null &&
                customer.DesiredProductIndex >= 0 && customer.DesiredProductIndex < products.Length)
            {
                ProductOption desired = products[customer.DesiredProductIndex];
                category = desired.category;
                productName = desired.productName ?? string.Empty;
                isInStock = IsProductInStock(desired);
            }
            else
            {
                productName = demoMissingProductName ?? string.Empty;
            }

            return true;
        }

        public void SetQuestionTimeoutPaused(int customerId, bool paused)
        {
            AgentRun customer = FindPendingQuestion(customerId);
            if (customer != null)
            {
                customer.QuestionTimeoutPaused = paused;
            }
        }

        public bool TryAnswerPlayerShelfChoice(
            int customerId,
            ProductCategory chosenCategory,
            out bool matchedCategory,
            out bool inStock,
            out Transform pickupLocation)
        {
            matchedCategory = false;
            inStock = false;
            pickupLocation = null;

            AgentRun customer = FindPendingQuestion(customerId);
            if (IsPaused || customer == null) return false;

            customer.QuestionTimeoutPaused = false;
            if (!customer.DemoQuestion && products != null &&
                customer.DesiredProductIndex >= 0 && customer.DesiredProductIndex < products.Length)
            {
                ProductOption desired = products[customer.DesiredProductIndex];
                matchedCategory = desired.category == chosenCategory;
                inStock = IsProductInStock(desired);
                if (matchedCategory && inStock)
                {
                    pickupLocation = desired.pickupLocation != null ? desired.pickupLocation : shelf;
                }
            }

            if (matchedCategory && inStock && pickupLocation != null)
            {
                customer.AnswerLocation = pickupLocation;
                customer.QuestionAnsweredUnavailable = false;
                customer.FollowDirectionsAt = 0f;
                customer.QuestionSeconds = Mathf.Max(customer.QuestionSeconds, QuestionAnimationSeconds);
            }
            else
            {
                customer.AnswerLocation = null;
                customer.QuestionAnsweredUnavailable = true;
                customer.QuestionSeconds = Mathf.Max(customer.QuestionSeconds, QuestionAnimationSeconds);
            }

            CompletedProductQuestions++;
            return true;
        }

        public bool TryResolveProductQuestionByEmployee(
            int customerId,
            out Transform pickupLocation,
            out bool inStock)
        {
            pickupLocation = null;
            inStock = false;

            AgentRun customer = FindPendingQuestion(customerId);
            if (IsPaused || customer == null) return false;

            customer.QuestionTimeoutPaused = false;
            if (!customer.DemoQuestion && products != null &&
                customer.DesiredProductIndex >= 0 && customer.DesiredProductIndex < products.Length)
            {
                ProductOption desired = products[customer.DesiredProductIndex];
                inStock = IsProductInStock(desired);
                if (inStock)
                {
                    pickupLocation = desired.pickupLocation != null ? desired.pickupLocation : shelf;
                }
            }

            customer.AnswerLocation = pickupLocation;
            customer.QuestionAnsweredUnavailable = pickupLocation == null;
            if (pickupLocation != null)
            {
                customer.FollowDirectionsAt = customer.QuestionSeconds + 0.75f;
            }
            else
            {
                customer.QuestionSeconds = Mathf.Max(customer.QuestionSeconds, QuestionAnimationSeconds);
            }

            CompletedProductQuestions++;
            return true;
        }

        public bool TrySpawnQuestionCustomer(bool? preferPlayer = null)
        {
            if (customerPrefab == null || leftSidewalkZone == null || rightSidewalkZone == null || entrance == null)
                return false;

            NavMeshAgent template = customerPrefab.GetComponent<NavMeshAgent>();
            if (template == null) return false;

            var filter = NpcNavigation.FilterFor(template);
            bool fromLeft = UnityEngine.Random.value < 0.5f;
            Transform spawnZone = fromLeft ? leftSidewalkZone : rightSidewalkZone;
            Transform destinationZone = fromLeft ? rightSidewalkZone : leftSidewalkZone;

            if (!NpcNavigation.TrySampleZone(spawnZone.position, sidewalkZoneSize, filter, SpawnOccupied, out Vector3 spawn, out _))
            {
                if (!NpcNavigation.TrySampleZone(spawnZone.position, sidewalkZoneSize, filter, null, out spawn, out _))
                {
                    return false;
                }
            }

            if (!NpcNavigation.TrySampleZone(destinationZone.position, sidewalkZoneSize, filter, null, out Vector3 destination, out _))
            {
                destination = destinationZone.position;
            }

            var instance = Instantiate(customerPrefab, spawn, spawnZone.rotation, transform);
            NavMeshAgent agent = instance.GetComponent<NavMeshAgent>();
            if (agent == null || !agent.isOnNavMesh)
            {
                Dispose(agent);
                return false;
            }

            int id = ++nextId;
            instance.name = $"손님 {id} (질문)";
            agent.avoidancePriority = 35 + id % 26;
            agent.radius = Mathf.Min(agent.radius, 0.26f);
            agent.stoppingDistance = Mathf.Min(agent.stoppingDistance, 0.1f);
            agent.speed = GetTravelSpeed(customerSpeed, false);

            if (characterRoster != null)
            {
                var fallback = instance.GetComponentInChildren<NpcCharacterAnimation>();
                var visual = characterRoster.ApplyRandom(instance.transform, fallback);
                if (requireRosterCharacter && (visual == null || visual == fallback))
                {
                    Dispose(agent);
                    return false;
                }
            }

            var run = new AgentRun(agent, Role.Customer, id, destination, isRunner: false)
            {
                ShoppingStyle = ShoppingStyle.AskForLocation,
                DebugForced = true
            };

            if (preferPlayer.HasValue)
            {
                run.PreferredQuestionTarget = preferPlayer.Value ? playerQuestionTarget : employeeQuestionTarget;
            }

            customers.Add(run);
            return true;
        }

        public bool TryResolveProductQuestion(int customerId, Transform respondent, out Transform pickupLocation)
        {
            pickupLocation = null;
            AgentRun customer = FindPendingQuestion(customerId);
            if (IsPaused || customer == null || respondent == null || customer.QuestionTarget != respondent ||
                (respondent.position - customer.Agent.transform.position).sqrMagnitude > 3f * 3f)
                return false;

            if (!customer.DemoQuestion)
            {
                ProductOption desired = products[customer.DesiredProductIndex];
                if (IsProductInStock(desired))
                    pickupLocation = desired.pickupLocation != null ? desired.pickupLocation : shelf;
            }
            customer.AnswerLocation = pickupLocation;
            customer.QuestionAnsweredUnavailable = pickupLocation == null;
            customer.ConfirmedUnavailableAnswer = pickupLocation == null && IsWantedStockout(customer);
            if (pickupLocation != null && respondent == employeeQuestionTarget)
                customer.FollowDirectionsAt = customer.QuestionSeconds + 0.9f;
            CompletedProductQuestions++;
            return true;
        }

        private AgentRun FindPendingQuestion(int customerId)
        {
            foreach (AgentRun customer in customers)
                if (customer.Id == customerId && customer.Agent != null &&
                    customer.StepIndex < customer.Sequence.Length && customer.Sequence[customer.StepIndex] == Step.Consider &&
                    customer.QuestionAsked && !customer.QuestionAnsweredUnavailable && customer.AnswerLocation == null)
                    return customer;
            return null;
        }

        // 선반 재고를 조회만 한다. 실제 재고 차감·매출 반영은 외부 시스템의 책임이다.
        public Func<string, bool> CanTakeFromShelf { get; set; }
        public event Action<int, string> ProductPickedUp;
        /// <summary>
        /// 손님이 찾던 상품의 재고가 0(품절 또는 진상 난장판)이라 빈손으로 퇴장할 때 발생한다.
        /// 인자: (customerId, productTag)
        /// </summary>
        public event Action<int, string> CustomerLeftWithoutStock;
        public bool WaitForExternalCheckout { get => waitForExternalCheckout; set => waitForExternalCheckout = value; }
        public Transform CheckoutLookTarget { get => checkoutLookTarget; set => checkoutLookTarget = value; }
        public Transform CheckoutItemSpot { get => checkoutItemSpot; set => checkoutItemSpot = value; }

        public static string GetProductTag(ProductCategory category)
        {
            switch (category)
            {
                case ProductCategory.Drink: return "Item_Drink";
                case ProductCategory.Snack: return "Item_Snack";
                case ProductCategory.Ramen: return "Item_Ramen";
                case ProductCategory.Daily: return "Item_Daily";
                case ProductCategory.IceCream: return "Item_IceCream";
                case ProductCategory.FreshFood: return "Item_FreshFood";
                case ProductCategory.Cigarette: return "Item_Cigarette";
                default: throw new ArgumentOutOfRangeException(nameof(category));
            }
        }

        public bool TryGetCurrentCheckout(out int customerId, out string productTag)
        {
            customerId = pendingCheckoutId;
            productTag = pendingCheckoutTag;
            return waitForExternalCheckout && pendingCheckoutId >= 0 && !pendingCheckoutApproved;
        }

        public bool TryCompleteCurrentCheckout(out int customerId)
        {
            customerId = -1;
            if (!TryCompleteCurrentCheckout(pendingCheckoutId)) return false;
            customerId = pendingCheckoutId;
            return true;
        }

        public bool TryCompleteCurrentCheckout(int expectedCustomerId)
        {
            if (IsPaused || !waitForExternalCheckout || expectedCustomerId < 0 ||
                pendingCheckoutId != expectedCustomerId || pendingCheckoutApproved)
                return false;
            pendingCheckoutApproved = true;
            pendingCheckoutProcessing = false;
            return true;
        }

        public void MarkCheckoutProcessing(int customerId)
        {
            if (pendingCheckoutId == customerId && !pendingCheckoutApproved)
            {
                pendingCheckoutProcessing = true;
            }
        }

        public bool TryGetCurrentCheckoutWait(out float waitedSeconds, out float patienceSeconds)
        {
            waitedSeconds = 0f;
            patienceSeconds = 0f;
            if (!waitForExternalCheckout || pendingCheckoutId < 0 || pendingCheckoutApproved)
                return false;

            for (int i = 0; i < customers.Count; i++)
            {
                AgentRun run = customers[i];
                if (run.Id == pendingCheckoutId && run.AtCheckoutCounter)
                {
                    waitedSeconds = run.CheckoutWaitSeconds;
                    patienceSeconds = run.CheckoutPatienceSeconds;
                    return true;
                }
            }
            return false;
        }

        public void SetCustomerSpeed(float speed) => SetSpeed(customers, ref customerSpeed, speed);
        public void SetPedestrianSpeed(float speed) => SetSpeed(pedestrians, ref pedestrianSpeed, speed);

        private static void SetSpeed(List<AgentRun> group, ref float currentSpeed, float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
                return;
            currentSpeed = Mathf.Clamp(value, MinimumMoveSpeed, MaximumMoveSpeed);
            foreach (AgentRun run in group)
                if (run.Agent != null)
                    run.Agent.speed = GetTravelSpeed(currentSpeed, run.IsRunner && run.Waste == null);
        }

        public void SetDay(int day)
        {
            Day = Mathf.Max(1, day);
            DayPopulation selected = new DayPopulation(1, 2, 2);
            int matchedDay = 0;
            foreach (DayPopulation entry in dayPopulations)
            {
                if (entry.day >= matchedDay && entry.day <= Day)
                {
                    selected = entry;
                    matchedDay = entry.day;
                }
            }

            SetCustomerTarget(selected.customers);
            SetPedestrianTarget(selected.pedestrians);
        }

        public void SetCustomerTarget(int count) => CustomerTarget = Mathf.Clamp(count, 0, MaxCustomers);

        public int GetCustomerGroupSize(int customerId) =>
            customers.Find(customer => customer.Id == customerId)?.GroupSize ?? 1;

        public void SetCustomerArrivalIntervalFactor(float factor)
        {
            if (float.IsNaN(factor) || float.IsInfinity(factor)) return;
            customerArrivalIntervalFactor = Mathf.Clamp(factor, 0.8f, 1.25f);
            nextCustomerSpawn = Time.time + Mathf.Max(0.25f, spawnInterval) * customerArrivalIntervalFactor;
        }
        public void SetPedestrianTarget(int count) => PedestrianTarget = Mathf.Clamp(count, 0, MaxPopulation);
        public void AdjustCustomerTarget(int delta) => SetCustomerTarget(CustomerTarget + delta);
        public void AdjustPedestrianTarget(int delta) => SetPedestrianTarget(PedestrianTarget + delta);

        public void SetPaused(bool paused)
        {
            IsPaused = paused;
            SetAgentsStopped(customers, paused);
            SetAgentsStopped(pedestrians, paused);
        }

        public void ResetForDayReplay()
        {
            ClearActivePopulation();
            nextCustomerSpawn = Time.time;
            nextPedestrianSpawn = Time.time;
        }

        public void GetQueueSnapshot(List<CheckoutWaitSnapshot> output) => checkoutQueue.CopySnapshot(output);

        private void Start()
        {
            if (!HasValidRoute())
            {
                Debug.LogError("NPC 테스트 씬의 프리팹 또는 이동 지점이 할당되지 않았습니다.", this);
                enabled = false;
                return;
            }

            SetDay(Day);
        }

        private bool HasValidRoute()
        {
            if (customerPrefab == null || !customerPrefab.TryGetComponent(out NavMeshAgent _) ||
                pedestrianPrefab == null || !pedestrianPrefab.TryGetComponent(out NavMeshAgent _) ||
                (requireRosterCharacter && (characterRoster == null || characterRoster.Count == 0)) ||
                leftSidewalkZone == null || rightSidewalkZone == null || leftSidewalkZone == rightSidewalkZone ||
                sidewalkZoneSize.x <= 0f || sidewalkZoneSize.y <= 0f ||
                entrance == null || shelf == null || checkout == null || exit == null || queueSlots.Length == 0)
            {
                return false;
            }

            return Array.TrueForAll(queueSlots, point => point != null);
        }

        private void Update()
        {
            TrimPopulation(customers, CustomerTarget);
            TrimPopulation(pedestrians, PedestrianTarget);
            if (IsPaused)
                return;

            float elapsed = Time.deltaTime;
            checkoutQueue.TickWaiting(elapsed);

            TickPopulation(customers, elapsed);
            TickPopulation(pedestrians, elapsed);
            FillPopulation(customers, CustomerTarget, Role.Customer, customerPrefab, ref nextCustomerSpawn);
            FillPopulation(pedestrians, PedestrianTarget, Role.Pedestrian, pedestrianPrefab, ref nextPedestrianSpawn);
        }

        private void FillPopulation(List<AgentRun> group, int target, Role role, GameObject prefab,
            ref float nextAttempt)
        {
            int available = target - group.Count;
            if (available <= 0 || Time.time < nextAttempt)
                return;

            float intervalFactor = role == Role.Customer ? customerArrivalIntervalFactor : 1f;
            nextAttempt = Time.time + Mathf.Max(0.25f, spawnInterval) * intervalFactor;
            var filter = NpcNavigation.FilterFor(prefab.GetComponent<NavMeshAgent>());
            bool fromLeft = UnityEngine.Random.value < 0.5f;
            Transform spawnZone = fromLeft ? leftSidewalkZone : rightSidewalkZone;
            Transform destinationZone = fromLeft ? rightSidewalkZone : leftSidewalkZone;
            if (!NpcNavigation.TrySampleZone(spawnZone.position, sidewalkZoneSize, filter, SpawnOccupied,
                    out Vector3 spawn, out bool hasWalkableSpawn))
            {
                if (!hasWalkableSpawn)
                    RouteFailures++;
                return;
            }

            if (!NpcNavigation.TrySampleZone(destinationZone.position, sidewalkZoneSize, filter, null,
                    out Vector3 destination, out _))
            {
                RouteFailures++;
                return;
            }

            if (role == Role.Pedestrian)
            {
                var pedestrian = CreateArrival(prefab, spawn, spawnZone.rotation, role, destination, false);
                if (pedestrian != null) group.Add(pedestrian);
                return;
            }

            int count = SampleCustomerParty(spawnZone.position, filter, spawn, ChooseCustomerArrivalSize(available));
            if (TryAdmitCustomers(prefab, spawnZone.rotation, destination, count))
                ScheduleNextCustomerSpawn();
        }

        private bool TryAdmitCustomers(GameObject prefab, Quaternion rotation, Vector3 destination, int count)
        {
            for (int i = 0; i < count; i++)
            {
                arrivingCustomers[i] = CreateArrival(prefab, arrivalPositions[i], rotation, Role.Customer, destination,
                    count > 1);
                if (arrivingCustomers[i] != null) continue;

                // Admit the whole party together. A failed member leaves no partial group.
                for (int j = 0; j < i; j++)
                {
                    Dispose(arrivingCustomers[j].Agent);
                    arrivingCustomers[j] = null;
                }
                return false;
            }

            int partyId = count > 1 ? ++nextCustomerGroupId : 0;
            for (int i = 0; i < count; i++)
            {
                AgentRun customer = arrivingCustomers[i];
                arrivingCustomers[i] = null;
                customer.GroupSize = count;
                AssignShoppingStyle(customer);
                customer.Agent.gameObject.name += count > 1
                    ? $" (일행 {partyId} · {i + 1}/{count}) ({customer.ShoppingStyle})"
                    : $" ({customer.ShoppingStyle})";
                customers.Add(customer);
            }
            return true;
        }

        private int ChooseCustomerArrivalSize(int available)
        {
            float chance = customerGroupArrivalChance;
            if (available < 2 || chance <= 0f || (chance < 1f && UnityEngine.Random.value >= chance))
                return 1;
            return UnityEngine.Random.Range(2, Mathf.Min(available, MaxCustomerGroupSize) + 1);
        }

        private int SampleCustomerParty(Vector3 zoneCenter, NavMeshQueryFilter filter, Vector3 first, int requested)
        {
            arrivalPositions[0] = first;
            int count = 1;
            while (count < requested && NpcNavigation.TrySampleZone(zoneCenter, sidewalkZoneSize, filter,
                       IsUnavailable, out Vector3 point, out _))
            {
                arrivalPositions[count++] = point;
            }
            return count;

            bool IsUnavailable(Vector3 point)
            {
                if ((point - first).sqrMagnitude > GroupSpawnRadius * GroupSpawnRadius || SpawnOccupied(point))
                    return true;
                // Party members need room for neighboring agents on narrow sidewalk spawn zones.
                for (int i = 0; i < count; i++)
                    if ((arrivalPositions[i] - point).sqrMagnitude < PartyMemberClearance * PartyMemberClearance)
                        return true;
                return false;
            }
        }

        private AgentRun CreateArrival(GameObject prefab, Vector3 spawn, Quaternion rotation, Role role,
            Vector3 destination, bool walksWithParty)
        {
            var instance = Instantiate(prefab, spawn, rotation, transform);
            NavMeshAgent agent = instance.GetComponent<NavMeshAgent>();
            if (!agent.isOnNavMesh)
            {
                Dispose(agent);
                RouteFailures++;
                return null;
            }

            int id = ++nextId;
            instance.name = role == Role.Customer ? $"손님 {id}" : $"행인 {id}";
            agent.avoidancePriority = 35 + id % 26;
            agent.radius = Mathf.Min(agent.radius, MaxArrivalAgentRadius);
            agent.stoppingDistance = Mathf.Min(agent.stoppingDistance, 0.1f);
            float runChance = role == Role.Customer ? customerRunChance : pedestrianRunChance;
            bool isRunner = !walksWithParty && runChance > 0f &&
                            (runChance >= 1f || UnityEngine.Random.value < runChance);
            agent.speed = GetTravelSpeed(role == Role.Customer ? customerSpeed : pedestrianSpeed, isRunner);
            instance.name += isRunner ? " (뛰기)" : " (걷기)";
            if (characterRoster != null)
            {
                var fallback = instance.GetComponentInChildren<NpcCharacterAnimation>();
                var visual = characterRoster.ApplyRandom(instance.transform, fallback);
                if (requireRosterCharacter && (visual == null || visual == fallback))
                {
                    Dispose(agent);
                    RouteFailures++;
                    return null;
                }
            }
            return new AgentRun(agent, role, id, destination, isRunner);
        }

        private void AssignShoppingStyle(AgentRun customer)
        {
            if (showcasePurchaseAndQuestion && showcaseCustomers < 3)
            {
                customer.ShoppingStyle = showcaseCustomers++ switch
                {
                    0 => ShoppingStyle.Direct,
                    1 => ShoppingStyle.AskForLocation,
                    _ => ShoppingStyle.AskWhenMissing
                };
                customer.DemoQuestion = customer.ShoppingStyle == ShoppingStyle.AskWhenMissing &&
                    !string.IsNullOrWhiteSpace(demoMissingProductName);
                return;
            }

            // Shuffle each group so all behaviors appear even in short test runs.
            if (shoppingStyles == null || shoppingStyles.IsComplete)
                shoppingStyles = CreateSearchOrder((int)ShoppingStyle.AskForLocation + 1);
            shoppingStyles.TryGetCurrent(out int index);
            shoppingStyles.Advance();
            customer.ShoppingStyle = (ShoppingStyle)index;

            if (customer.ShoppingStyle == ShoppingStyle.Deliberating || customer.ShoppingStyle == ShoppingStyle.Indecisive ||
                customer.ShoppingStyle == ShoppingStyle.HesitateAndLeave)
            {
                if (customer.ShoppingStyle == ShoppingStyle.Deliberating && browsingWaypoints.Length > 0)
                    customer.AisleIndex = UnityEngine.Random.Range(0, Mathf.Min(2, browsingWaypoints.Length));
                customer.RequiredConsiderSeconds = UnityEngine.Random.Range(hesitationMinSeconds,
                    Mathf.Max(hesitationMinSeconds, hesitationMaxSeconds));
                if (customer.ShoppingStyle == ShoppingStyle.Indecisive)
                {
                    if (browsingWaypoints.Length > 0)
                        customer.AisleIndex = UnityEngine.Random.Range(browsingWaypoints.Length / 2, browsingWaypoints.Length);
                    customer.RequiredConsiderSeconds *= 2f;
                }
            }
        }

        private static NpcSearchOrder CreateSearchOrder(int count) =>
            new NpcSearchOrder(count, new System.Random(UnityEngine.Random.Range(0, int.MaxValue)));

        private void ScheduleNextCustomerSpawn()
        {
            nextCustomerSpawn = Time.time + UnityEngine.Random.Range(
                MinimumCustomerRespawnDelay, MaximumCustomerRespawnDelay) * customerArrivalIntervalFactor;
        }

        private bool SpawnOccupied(Vector3 point) =>
            SpawnOccupied(point, customers) || SpawnOccupied(point, pedestrians);

        private static bool SpawnOccupied(Vector3 point, List<AgentRun> group)
        {
            foreach (AgentRun run in group)
            {
                if (run.Agent != null && (run.Agent.transform.position - point).sqrMagnitude < SpawnClearance * SpawnClearance)
                    return true;
            }

            return false;
        }

        private void TickPopulation(List<AgentRun> group, float elapsed)
        {
            int i = 0;
            while (i < group.Count)
            {
                AgentRun run = group[i];
                Result result = run.Agent == null ? Result.Failure : TickSequence(run, elapsed);
                if (result == Result.Running)
                {
                    i++;
                    continue;
                }

                if (result == Result.Failure)
                    RouteFailures++;
                else if (run.Role == Role.Customer)
                {
                    CompletedCustomers++;
                    if (run.Dining == DiningPlan.LeaveImmediately)
                        CompletedDirectPurchaseExits++;
                    // The spawn pass runs after this one, so start the delay before removing the customer.
                    ScheduleNextCustomerSpawn();
                }
                else
                    CompletedPedestrians++;
                RemoveAgent(group, i);
            }
        }

        private Result TickSequence(AgentRun run, float elapsed)
        {
            Step step = run.Sequence[run.StepIndex];
            Result result = TickStep(run, step, elapsed);
            if (result != Result.Failure)
                UpdateAnimation(run, step, result);
            if (result != Result.Success)
                return result;

            if (step == Step.Enter) CustomerEntered?.Invoke(run.Id);
            if (step == Step.Exit)
            {
                CustomerQuestionResult reply = CustomerQuestionResult.None;
                if (!run.DemoQuestion && run.QuestionAsked)
                {
                    if (run.ConfirmedUnavailableAnswer) reply = CustomerQuestionResult.Unavailable;
                    else if (run.AnswerLocation != null) reply = CustomerQuestionResult.Directions;
                    else if (run.QuestionTimedOut) reply = CustomerQuestionResult.TimedOut;
                }
                CustomerExited?.Invoke(run.Id, run.WantedProductTag, run.ConfirmedStockout, reply);
            }

            run.Navigation.ClearTarget();
            run.BrowseSeconds = 0f;
            run.ConsiderLookTarget = null;
            run.AtCheckoutCounter = false;
            run.CheckoutWaitSeconds = 0f;
            run.CheckoutStallSeconds = 0f;
            run.StepIndex++;
            return run.StepIndex == run.Sequence.Length ? Result.Success : Result.Running;
        }

        private void UpdateAnimation(AgentRun run, Step step, Result result)
        {
            var presentation = run.Animation;
            if (presentation == null)
                return;

            Vector3 velocity = run.Agent.velocity;
            velocity.y = 0f;
            float speed = velocity.magnitude;

            if (result == Result.Running)
            {
                if (step == Step.Sit && run.Sitting)
                    return;
                if (step == Step.DisposeDiningWaste)
                    return; // Carry and disposal each set the appropriate animation as they move or stop.
                if (step == Step.Browse && run.BrowseSeconds > 0f)
                    return; // The pickup step updates the reach target and progress.
                if (step == Step.Consider)
                {
                    if (run.SeekingHelp && run.QuestionAsked)
                    {
                        Vector3? qTarget = run.QuestionTarget != null
                            ? (Vector3?)(run.QuestionTarget.position + Vector3.up * 1.4f)
                            : null;
                        presentation.Show(NpcAnimationState.Ask, qTarget);
                        return;
                    }

                    if (speed <= 0.08f && (run.ConsiderSeconds > 0f || run.ShelfWaitSeconds > 0f))
                    {
                        presentation.Show(NpcAnimationState.Consider, run.ConsiderLookTarget);
                        return;
                    }
                }
                if (step == Step.Checkout && run.AtCheckoutCounter)
                {
                    presentation.Show(NpcAnimationState.Wait, GetCheckoutCounterLookTarget());
                    return;
                }
            }

            if (speed > 0.08f)
                presentation.Show(run.IsRunner ? NpcAnimationState.Run : NpcAnimationState.Walk);
            else
                presentation.Show(run.Role == Role.Customer ? NpcAnimationState.Wait : NpcAnimationState.Idle);
        }

        private static Vector3? GetProductLookTarget(ProductOption option)
        {
            if (option.shelfItem != null)
                return option.shelfItem.transform.position;
            if (option.shelfLookTarget != null)
                return option.shelfLookTarget.position;
            return null;
        }

        private Vector3? GetCheckoutCounterLookTarget()
        {
            if (checkoutLookTarget != null)
                return checkoutLookTarget.position;
            if (checkout != null)
                return checkout.position + checkout.forward * 1.5f + Vector3.up * 1.35f;
            return null;
        }

        private static float GetTravelSpeed(float walkSpeed, bool isRunner) =>
            isRunner ? walkSpeed * RunnerSpeedMultiplier : walkSpeed;

        private static void FaceInteraction(NavMeshAgent agent, Vector3 target, float elapsed)
        {
            Vector3 direction = target - agent.transform.position;
            direction.y = 0f;
            if (direction.sqrMagnitude > 0.0025f)
                agent.transform.rotation = Quaternion.RotateTowards(agent.transform.rotation,
                    Quaternion.LookRotation(direction), 540f * elapsed);
        }

        private Result TickStep(AgentRun run, Step step, float elapsed)
        {
            switch (step)
            {
                case Step.Enter:
                    Result entranceResult = run.Navigation.MoveTo(run.Agent, entrance, elapsed);
                    if (entranceResult == Result.Success && run.ShoppingStyle == ShoppingStyle.HesitateAndLeave)
                    {
                        run.Agent.isStopped = true;
                        run.Agent.velocity = Vector3.zero;
                    }
                    return entranceResult;
                case Step.Consider:
                    return ConsiderPurchase(run, elapsed);
                case Step.Browse:
                    return PickUpProduct(run, elapsed);
                case Step.Queue:
                    return WaitInLine(run, elapsed);
                case Step.Checkout:
                    return CheckOut(run, elapsed);
                case Step.Sit:
                    return SitAfterCheckout(run, elapsed);
                case Step.DisposeDiningWaste:
                    return DisposeDiningWaste(run, elapsed);
                case Step.Exit:
                    return run.Navigation.MoveTo(run.Agent, exit, elapsed);
                case Step.Outside:
                case Step.WalkSidewalk:
                    return run.Navigation.MoveTo(run.Agent, run.SidewalkDestination, elapsed);
                default:
                    return Result.Failure;
            }
        }

        private Result SitAfterCheckout(AgentRun run, float elapsed)
        {
            if (enableDiningOutcomes && run.Dining == DiningPlan.Unassigned)
                run.Dining = ChooseDiningPlan(run);
            if (run.Dining == DiningPlan.LeaveImmediately)
                return Result.Success;

            if (!run.Sitting)
            {
                if ((seatedCustomer != null && seatedCustomer != run) || customerSeat == null ||
                    (run.Dining == DiningPlan.Unassigned && customerSeatedSeconds <= 0f) ||
                    run.Animation == null || !run.Animation.CanShow(NpcAnimationState.SitDown) ||
                    !run.Animation.CanShow(NpcAnimationState.Seated))
                    return SkipDining(run);

                seatedCustomer = run;
                Transform approach = customerSeatApproach != null ? customerSeatApproach : customerSeat;
                Result arrival = run.Navigation.MoveTo(run.Agent, approach, elapsed);
                if (arrival == Result.Running) return Result.Running;
                if (arrival == Result.Failure)
                {
                    seatedCustomer = null;
                    return SkipDining(run);
                }
                run.Agent.ResetPath();
                run.Agent.isStopped = true;
                run.Agent.updatePosition = false;
                run.Agent.updateRotation = false;
                run.Agent.transform.SetPositionAndRotation(customerSeat.position, customerSeat.rotation);
                InitializeSeatedMeal(run);
                run.Sitting = true;
            }

            run.SitSeconds += elapsed;
            float sitDownSeconds = NpcCharacterAnimation.SitDownSeconds;
            if (run.SitSeconds < sitDownSeconds)
            {
                run.Animation.Show(NpcAnimationState.SitDown);
                return Result.Running;
            }

            float mealSeconds = run.SitSeconds - sitDownSeconds;
            if (mealSeconds < run.MealSeconds)
            {
                ShowSeatedMeal(run, mealSeconds / run.MealSeconds);
                return Result.Running;
            }

            if (run.DiningStandUp && mealSeconds < run.MealSeconds + DiningStandUpSeconds)
            {
                run.Meal?.Release();
                run.Meal = null;
                run.Animation.Show(NpcAnimationState.DiningStandUp);
                return Result.Running;
            }

            if (!run.Agent.isOnNavMesh)
                return Result.Failure;
            run.Agent.transform.position = run.Agent.nextPosition;
            run.Agent.updatePosition = true;
            run.Agent.updateRotation = true;
            run.Agent.isStopped = false;
            run.Sitting = false;
            seatedCustomer = null;
            CompletedSeatVisits++;
            FinishDining(run);
            return Result.Success;
        }

        private DiningPlan ChooseDiningPlan(AgentRun run)
        {
            if (customerDiningTable == null || GetMealAnimation(run.Product.category) == NpcAnimationState.Seated ||
                !RollChance(customerDiningChance))
                return DiningPlan.LeaveImmediately;

            return customerTrashBinApproach != null && customerTrashBinOpening != null &&
                RollChance(customerDisposeWasteChance) ? DiningPlan.DisposeWaste : DiningPlan.LeaveWaste;
        }

        private static bool RollChance(float chance) =>
            chance >= 1f || (chance > 0f && UnityEngine.Random.value < chance);

        private static NpcAnimationState GetMealAnimation(ProductCategory category) => category switch
        {
            ProductCategory.Drink => NpcAnimationState.Drink,
            ProductCategory.Ramen => NpcAnimationState.EatBowl,
            ProductCategory.Snack or ProductCategory.FreshFood or ProductCategory.IceCream => NpcAnimationState.EatPlate,
            _ => NpcAnimationState.Seated
        };

        private static Result SkipDining(AgentRun run)
        {
            if (run.Dining != DiningPlan.Unassigned)
                run.Dining = DiningPlan.LeaveImmediately;
            return Result.Success;
        }

        private void InitializeSeatedMeal(AgentRun run)
        {
            run.MealAnimation = NpcAnimationState.Seated;
            run.MealSeconds = customerSeatedSeconds;
            if (run.Dining == DiningPlan.Unassigned)
                return;

            float minimum = Mathf.Max(1f, customerDiningSeconds.x);
            run.MealSeconds = UnityEngine.Random.Range(minimum, Mathf.Max(minimum, customerDiningSeconds.y));
            NpcAnimationState mealAnimation = GetMealAnimation(run.Product.category);
            if (run.Animation.CanShow(mealAnimation))
                run.MealAnimation = mealAnimation;
            run.DiningStandUp = run.Animation.CanShow(NpcAnimationState.DiningStandUp);
        }

        private void ShowSeatedMeal(AgentRun run, float progress)
        {
            if (run.Dining == DiningPlan.Unassigned || customerDiningTable == null)
            {
                run.Animation.Show(NpcAnimationState.Seated);
                return;
            }

            if (run.Meal == null)
            {
                GameObject mealSource = run.Product.shelfItem != null ? run.Product.shelfItem : run.Product.visualPrefab;
                if (mealSource == null)
                    mealSource = productPrefab;
                run.Meal = NpcDiningProp.Create("취식 중인 상품", mealSource, 0.21f, new Color(0.91f, 0.70f, 0.39f));
                run.Meal.Place(customerDiningTable, customerDiningTable.position);
            }

            run.Animation.Show(run.MealAnimation, customerDiningTable.position, progress);
            if (run.MealAnimation == NpcAnimationState.Drink)
                run.Meal.Hold(run.Agent.transform, run.Animation, HeldDrinkOffset);
        }

        private void FinishDining(AgentRun run)
        {
            run.Meal?.Release();
            run.Meal = null;
            if (run.Dining == DiningPlan.Unassigned)
                return;
            if (run.Dining == DiningPlan.LeaveWaste)
                LeaveWasteAtTable(run);
            else
            {
                run.Waste = CreateWaste();
                run.Waste.Hold(run.Agent.transform, run.Animation, CarriedWasteOffset);
                run.Agent.speed = customerSpeed;
            }
        }

        private Result DisposeDiningWaste(AgentRun run, float elapsed)
        {
            if (run.Dining != DiningPlan.DisposeWaste)
                return Result.Success;

            if (customerTrashBinOpening == null || !run.Agent.isOnNavMesh)
            {
                LeaveWasteAtTable(run);
                ResumeTravelAfterDisposal(run);
                return Result.Success;
            }

            if (run.TrashDisposalSeconds <= 0f)
            {
                Result approach = MoveToDiningBin(run, elapsed);
                if (approach == Result.Failure)
                {
                    LeaveWasteAtTable(run);
                    ResumeTravelAfterDisposal(run);
                    return Result.Success;
                }
                if (approach == Result.Running)
                {
                    run.Animation.Show(NpcAnimationState.CarryTrash);
                    run.Waste?.Hold(run.Agent.transform, run.Animation, CarriedWasteOffset);
                    return Result.Running;
                }
                run.Agent.isStopped = true;
            }

            FaceInteraction(run.Agent, customerTrashBinOpening.position, elapsed);
            run.TrashDisposalSeconds += elapsed;
            float progress = run.TrashDisposalSeconds / TrashDisposalDuration;
            run.Animation.Show(NpcAnimationState.DiscardTrash, customerTrashBinOpening.position, progress);
            MoveWasteIntoBin(run, progress);

            if (progress < 1f)
                return Result.Running;

            run.Waste?.Release();
            run.Waste = null;
            if (customerWasteBin != null) customerWasteBin.AddWrapper();
            ResumeTravelAfterDisposal(run);
            CompletedDiningDisposals++;
            return Result.Success;
        }

        private Result MoveToDiningBin(AgentRun run, float elapsed)
        {
            if (!run.ReachedTrashAisle && customerTrashAisleWaypoint != null)
            {
                Result aisle = run.Navigation.MoveTo(run.Agent, customerTrashAisleWaypoint, elapsed);
                if (aisle != Result.Success) return aisle;
                run.ReachedTrashAisle = true;
            }
            return run.Navigation.MoveTo(run.Agent, customerTrashBinApproach, elapsed);
        }

        private void ResumeTravelAfterDisposal(AgentRun run)
        {
            if (run.TrashDisposalSeconds > 0f && run.Agent.isOnNavMesh)
                run.Agent.isStopped = false;
            run.TrashDisposalSeconds = 0f;
            run.Agent.speed = GetTravelSpeed(customerSpeed, run.IsRunner);
        }

        private void MoveWasteIntoBin(AgentRun run, float progress)
        {
            if (run.Waste == null)
                return;

            if (progress < TrashReleaseProgress)
            {
                run.Waste.Hold(run.Agent.transform, run.Animation, CarriedWasteOffset);
                return;
            }

            Transform waste = run.Waste.Visual.transform;
            if (!run.WasteReleased)
            {
                run.WasteReleased = true;
                run.WasteReleasePosition = waste.position;
                waste.SetParent(customerTrashBinOpening, true);
            }

            float fall = Mathf.InverseLerp(TrashReleaseProgress, 1f, progress);
            waste.position = Vector3.Lerp(run.WasteReleasePosition, customerTrashBinOpening.position -
                customerTrashBinOpening.up * 0.26f, fall * fall);
        }

        private NpcDiningProp CreateWaste() =>
            NpcDiningProp.Create("취식 쓰레기", customerDiningWastePrefab, 0.14f, new Color(0.88f, 0.81f, 0.66f),
                foldedFallback: true);

        private void LeaveWasteAtTable(AgentRun run)
        {
            if (customerDiningTable == null)
                return;

            int slot = tableWaste.FindIndex(waste => waste == null);
            if (slot < 0)
            {
                slot = tableWaste.Count;
                tableWaste.Add(null);
            }

            // Table waste stays in the scene after the associated customer is removed.
            NpcDiningProp waste = run.Waste ?? CreateWaste();
            run.Waste = null;
            run.Dining = DiningPlan.LeaveWaste;
            Vector3 side = customerSeat != null ? customerSeat.right : customerDiningTable.right;
            Vector3 forward = customerSeat != null ? customerSeat.forward : customerDiningTable.forward;
            Vector3 offset = forward * (0.18f + slot % 6 / 3 * 0.15f) + side * ((slot % 3 - 1) * 0.16f);
            offset += customerDiningTable.up * (slot / 6 * 0.018f);
            waste.Place(customerDiningTable, customerDiningTable.position + offset);
            tableWaste[slot] = waste.Visual;
            CustomerLeftDiningWaste?.Invoke(run.Id, waste.Visual);
        }

        private Result ConsiderPurchase(AgentRun customer, float elapsed)
        {
            if (products == null || products.Length == 0)
                return LeaveWithoutPurchase(customer);

            if (customer.SeekingHelp)
                return AskForProduct(customer, elapsed);

            switch (customer.ShoppingStyle)
            {
                case ShoppingStyle.Direct:
                    return ChooseDisplayedProduct(customer);
                case ShoppingStyle.HesitateAndLeave:
                    customer.ConsiderSeconds += elapsed;
                    if (customer.ConsiderSeconds < customer.RequiredConsiderSeconds)
                    {
                        if (shelf != null)
                        {
                            FaceInteraction(customer.Agent, shelf.position, elapsed);
                            customer.ConsiderLookTarget = shelf.position + Vector3.up * 1.35f;
                        }
                        else
                        {
                            customer.ConsiderLookTarget = customer.Agent.transform.position +
                                customer.Agent.transform.forward * 2f + Vector3.up * 1.35f;
                        }
                        return Result.Running;
                    }
                    if (!customer.Agent.isOnNavMesh)
                        return Result.Failure;
                    customer.Agent.isStopped = false;
                    return LeaveWithoutPurchase(customer);
                case ShoppingStyle.Deliberating:
                    return PauseAndChooseProduct(customer, elapsed);
                case ShoppingStyle.Indecisive:
                    return ConsiderMultipleProducts(customer, elapsed);
                case ShoppingStyle.AskForLocation:
                    int firstProduct = UnityEngine.Random.Range(0, products.Length);
                    customer.DesiredProductIndex = -1;
                    for (int offset = 0; offset < products.Length; offset++)
                    {
                        int index = (firstProduct + offset) % products.Length;
                        if (!IsProductInStock(products[index]) || customers.Exists(other => other.ProductIndex == index))
                            continue;
                        customer.DesiredProductIndex = index;
                        break;
                    }
                    if (customer.DesiredProductIndex < 0)
                        customer.DesiredProductIndex = ChooseSearchTarget();
                    RememberDesiredProduct(customer);
                    customer.SeekingHelp = true;
                    return AskForProduct(customer, elapsed);
                case ShoppingStyle.AskWhenMissing:
                case ShoppingStyle.LeaveWhenMissing:
                    return SearchShelves(customer, elapsed);
                default:
                    return LeaveWithoutPurchase(customer);
            }
        }

        private Result ConsiderMultipleProducts(AgentRun customer, float elapsed)
        {
            if (customer.SearchOrder == null)
                customer.SearchOrder = CreateSearchOrder(products.Length);
            if (!customer.SearchOrder.TryGetCurrent(out int index))
                return ChooseDisplayedProduct(customer);

            var product = products[index];
            Transform location = product.pickupLocation != null ? product.pickupLocation : shelf;
            Result movement = customer.Navigation.MoveTo(customer.Agent, location, elapsed);
            if (movement == Result.Failure)
            {
                customer.SearchOrder.Advance();
                customer.Navigation.ClearTarget();
                return Result.Running;
            }
            if (movement != Result.Success)
            {
                customer.ConsiderLookTarget = null;
                return Result.Running;
            }

            if (customer.ShelfWaitDuration <= 0f)
            {
                customer.ShelfWaitDuration = UnityEngine.Random.Range(1f, 5f);
                if (customer.Agent.isOnNavMesh)
                {
                    customer.Agent.isStopped = true;
                    customer.Agent.velocity = Vector3.zero;
                }
            }
            customer.ShelfWaitSeconds += elapsed;
            if (customer.ShelfWaitSeconds < customer.ShelfWaitDuration)
            {
                Vector3? lookTarget = GetProductLookTarget(product);
                customer.ConsiderLookTarget = lookTarget;
                if (lookTarget.HasValue)
                    FaceInteraction(customer.Agent, lookTarget.Value, elapsed);
                return Result.Running;
            }

            if (customer.Agent.isOnNavMesh)
                customer.Agent.isStopped = false;
            customer.SearchOrder.Advance();
            customer.Navigation.ClearTarget();
            customer.ShelfWaitSeconds = 0f;
            customer.ShelfWaitDuration = 0f;
            if (customer.SearchOrder.VisitedCount >= Mathf.Min(3, products.Length))
                return ChooseDisplayedProduct(customer);
            return Result.Running;
        }

        private Result ChooseDisplayedProduct(AgentRun customer)
        {
            int start = UnityEngine.Random.Range(0, products.Length);
            for (int offset = 0; offset < products.Length; offset++)
            {
                int index = (start + offset) % products.Length;
                if (IsProductInStock(products[index]) && TryReserveSpecificProduct(customer, index))
                    return Result.Success;
            }

            if (products.Length > 0)
            {
                CustomerLeftWithoutStock?.Invoke(customer.Id, GetProductTag(products[start].category));
            }
            return LeaveWithoutPurchase(customer);
        }

        private Result PauseAndChooseProduct(AgentRun customer, float elapsed)
        {
            if (customer.AisleIndex < browsingWaypoints.Length)
            {
                Result movement = customer.Navigation.MoveTo(
                    customer.Agent, browsingWaypoints[customer.AisleIndex], elapsed);
                if (movement == Result.Running)
                {
                    customer.ConsiderLookTarget = null;
                    return Result.Running;
                }

                customer.LastAisleIndex = customer.AisleIndex;
                customer.AisleIndex = browsingWaypoints.Length;
                customer.Navigation.ClearTarget();
                if (customer.Agent.isOnNavMesh)
                {
                    if (customer.Agent.hasPath)
                        customer.Agent.ResetPath();
                    customer.Agent.velocity = Vector3.zero;
                }
            }

            customer.ConsiderSeconds += elapsed;
            if (customer.ConsiderSeconds < customer.RequiredConsiderSeconds)
            {
                if (customer.LastAisleIndex >= 0 && customer.LastAisleIndex < browsingWaypoints.Length &&
                    browsingWaypoints[customer.LastAisleIndex] != null)
                {
                    Transform wp = browsingWaypoints[customer.LastAisleIndex];
                    Vector3 lookPos = wp.position + wp.forward * 2.0f + Vector3.up * 1.25f;
                    FaceInteraction(customer.Agent, lookPos, elapsed);
                    customer.ConsiderLookTarget = lookPos;
                }
                else if (shelf != null)
                {
                    FaceInteraction(customer.Agent, shelf.position, elapsed);
                    customer.ConsiderLookTarget = shelf.position + Vector3.up * 1.25f;
                }
                return Result.Running;
            }

            return ChooseDisplayedProduct(customer);
        }

        private Result SearchShelves(AgentRun customer, float elapsed)
        {
            if (customer.SearchOrder == null)
            {
                customer.SearchOrder = CreateSearchOrder(products.Length);
                customer.DesiredProductIndex = customer.DemoQuestion ? -1 : ChooseSearchTarget();
                RememberDesiredProduct(customer);
            }

            if ((customer.DemoQuestion && customer.SearchOrder.VisitedCount >= 2) ||
                !customer.SearchOrder.TryGetCurrent(out int index))
                return HandleMissingProduct(customer);

            ProductOption option = products[index];
            Transform location = option.pickupLocation != null ? option.pickupLocation : shelf;
            Result movement = customer.Navigation.MoveTo(customer.Agent, location, elapsed);
            if (movement == Result.Running)
            {
                customer.ConsiderLookTarget = null;
                return Result.Running;
            }

            if (movement == Result.Success && customer.ShoppingStyle == ShoppingStyle.LeaveWhenMissing)
            {
                if (customer.ShelfWaitDuration <= 0f)
                {
                    customer.ShelfWaitDuration = UnityEngine.Random.Range(1f, 5f);
                    if (customer.Agent.isOnNavMesh)
                    {
                        customer.Agent.isStopped = true;
                        customer.Agent.velocity = Vector3.zero;
                    }
                }
                customer.ShelfWaitSeconds += elapsed;
                if (customer.ShelfWaitSeconds < customer.ShelfWaitDuration)
                {
                    Vector3? lookTarget = GetProductLookTarget(option);
                    customer.ConsiderLookTarget = lookTarget;
                    if (lookTarget.HasValue)
                        FaceInteraction(customer.Agent, lookTarget.Value, elapsed);
                    return Result.Running;
                }
                if (customer.Agent.isOnNavMesh)
                    customer.Agent.isStopped = false;
                customer.ShelfWaitSeconds = 0f;
                customer.ShelfWaitDuration = 0f;
            }

            customer.SearchOrder.Advance();
            customer.Navigation.ClearTarget();
            if (movement == Result.Success && index == customer.DesiredProductIndex &&
                IsProductInStock(option) && TryReserveSpecificProduct(customer, index))
                return Result.Success;

            return Result.Running;
        }

        private int ChooseSearchTarget()
        {
            if (!string.IsNullOrEmpty(demoMissingProductName))
            {
                int demo = Array.FindIndex(products, item => item.unstocked && item.productName == demoMissingProductName);
                if (demo >= 0) return demo;
            }

            return UnityEngine.Random.Range(0, products.Length);
        }

        private bool IsProductInStock(ProductOption option) =>
            !option.unstocked && (option.shelfItem == null || option.shelfItem.activeInHierarchy) &&
            (CanTakeFromShelf == null || CanTakeFromShelf(GetProductTag(option.category)));

        private Result HandleMissingProduct(AgentRun customer)
        {
            if (customer.ShoppingStyle != ShoppingStyle.AskWhenMissing || customer.QuestionAsked)
            {
                NotifyLeftWithoutDesiredStock(customer);
                return LeaveWithoutPurchase(customer, checkStock: true);
            }

            customer.SeekingHelp = true;
            return Result.Running;
        }

        private void NotifyLeftWithoutDesiredStock(AgentRun customer)
        {
            if (IsWantedStockout(customer))
                CustomerLeftWithoutStock?.Invoke(customer.Id, customer.WantedProductTag);
        }

        private void RememberDesiredProduct(AgentRun customer)
        {
            int index = customer.DesiredProductIndex;
            if (!customer.DemoQuestion && index >= 0 && index < products.Length)
                customer.WantedProductTag = GetProductTag(products[index].category);
        }

        private Result LeaveWithoutPurchase(AgentRun customer, bool checkStock = false)
        {
            if (checkStock) customer.ConfirmedStockout = IsWantedStockout(customer);
            customer.StepIndex = Array.IndexOf(customer.Sequence, Step.Exit) - 1;
            return Result.Success;
        }

        private bool IsWantedStockout(AgentRun customer) =>
            !string.IsNullOrEmpty(customer.WantedProductTag) && CanTakeFromShelf != null &&
            !CanTakeFromShelf(customer.WantedProductTag);

        private Result AskForProduct(AgentRun customer, float elapsed)
        {
            if (!customer.QuestionAsked)
            {
                customer.QuestionTravelSeconds += elapsed;
                if (customer.QuestionTravelSeconds >= questionTimeout || !TryFindQuestionApproach(customer))
                    return LeaveWithoutPurchase(customer);
                Result movement = customer.Navigation.MoveTo(customer.Agent, customer.QuestionApproach, elapsed);
                if (movement == Result.Failure)
                    return LeaveWithoutPurchase(customer);
                if (movement != Result.Success) return Result.Running;
                customer.QuestionAsked = true;
                string name = customer.DemoQuestion ? demoMissingProductName : products[customer.DesiredProductIndex].productName;
                CustomerAskedForProduct?.Invoke(customer.Id, name,
                    customer.QuestionTarget);
            }
            float minimumQuestionTime = customer.Animation != null ? Mathf.Min(questionTimeout, QuestionAnimationSeconds) : 0f;
            if (customer.Animation != null && customer.QuestionTarget != null)
                FaceInteraction(customer.Agent, customer.QuestionTarget.position, elapsed);
            if (customer.QuestionSeconds >= Mathf.Max(minimumQuestionTime, customer.FollowDirectionsAt) &&
                customer.AnswerLocation != null && IsProductInStock(products[customer.DesiredProductIndex]))
            {
                if (!TryReserveSpecificProduct(customer, customer.DesiredProductIndex))
                {
                    customer.ProductIndex = customer.DesiredProductIndex;
                    customer.Product = products[customer.DesiredProductIndex];
                }
                ProductOption product = customer.Product;
                product.pickupLocation = customer.AnswerLocation;
                customer.Product = product;
                return Result.Success;
            }
            if (customer.QuestionAnsweredUnavailable && customer.QuestionSeconds >= minimumQuestionTime)
                return LeaveWithoutPurchase(customer, checkStock: true);
            if (!customer.QuestionTimeoutPaused)
                customer.QuestionSeconds += elapsed;
            if (customer.QuestionSeconds < questionTimeout) return Result.Running;
            customer.QuestionTimedOut = customer.AnswerLocation == null && !customer.QuestionAnsweredUnavailable;
            NotifyLeftWithoutDesiredStock(customer);
            return LeaveWithoutPurchase(customer, checkStock: true);
        }

        private bool TryFindQuestionApproach(AgentRun customer)
        {
            Transform target = customer.QuestionTarget;
            if (target != null && target.gameObject.activeInHierarchy &&
                (target.position - customer.QuestionTargetPosition).sqrMagnitude < 0.6f * 0.6f)
                return true;

            if (customer.PreferredQuestionTarget != null && customer.PreferredQuestionTarget.gameObject.activeInHierarchy)
            {
                Transform other = customer.PreferredQuestionTarget == playerQuestionTarget
                    ? employeeQuestionTarget
                    : playerQuestionTarget;
                return TrySetQuestionApproach(customer, customer.PreferredQuestionTarget) || TrySetQuestionApproach(customer, other);
            }

            bool playerCloser = playerQuestionTarget != null && (employeeQuestionTarget == null ||
                (playerQuestionTarget.position - customer.Agent.transform.position).sqrMagnitude <
                (employeeQuestionTarget.position - customer.Agent.transform.position).sqrMagnitude);
            Transform first = playerCloser ? playerQuestionTarget : employeeQuestionTarget;
            Transform second = playerCloser ? employeeQuestionTarget : playerQuestionTarget;
            return TrySetQuestionApproach(customer, first) || TrySetQuestionApproach(customer, second);
        }

        private static bool TrySetQuestionApproach(AgentRun customer, Transform target)
        {
            if (target == null || !target.gameObject.activeInHierarchy ||
                !customer.Navigation.TryFindApproach(customer.Agent, target.position, out Vector3 approach))
                return false;

            customer.QuestionTarget = target;
            customer.QuestionTargetPosition = target.position;
            customer.QuestionApproach = approach;
            return true;
        }

        private bool TryReserveSpecificProduct(AgentRun customer, int index)
        {
            ProductOption option = products[index];
            foreach (AgentRun other in customers)
            {
                if (other == customer || other.ProductIndex < 0) continue;
                if (other.ProductIndex == index ||
                    (option.shelfItem != null && option.shelfItem == other.Product.shelfItem) ||
                    (!string.IsNullOrEmpty(option.productName) && option.productName == other.Product.productName))
                    return false;
            }
            customer.ProductIndex = index;
            customer.Product = option;
            if (!customer.DemoQuestion)
                customer.WantedProductTag ??= GetProductTag(option.category);
            return true;
        }

        private Result PickUpProduct(AgentRun customer, float elapsed)
        {
            Transform pickup = customer.Product.pickupLocation != null ? customer.Product.pickupLocation : shelf;
            Result movement = customer.Navigation.MoveTo(customer.Agent, pickup, elapsed);
            if (movement != Result.Success)
                return movement;

            float duration = customer.Animation != null ? Mathf.Max(browseDuration, PickupAnimationSeconds) : browseDuration;
            const float pointSeconds = 0.85f;
            Vector3? target = GetProductLookTarget(customer.Product);
            bool pointBeforePickup = customer.Animation != null && target.HasValue &&
                customer.Product.category == ProductCategory.Cigarette;
            customer.BrowseSeconds += elapsed;
            if (customer.Animation != null)
            {
                if (target.HasValue)
                    FaceInteraction(customer.Agent, target.Value, elapsed);
                if (pointBeforePickup && customer.BrowseSeconds < pointSeconds)
                {
                    customer.Animation.Show(NpcAnimationState.Point, target);
                    return Result.Running;
                }

                float pickupElapsed = customer.BrowseSeconds - (pointBeforePickup ? pointSeconds : 0f);
                customer.Animation.Show(NpcAnimationState.Pickup, target,
                    Mathf.Clamp01(pickupElapsed / duration) * 0.6f);
            }
            if (customer.BrowseSeconds < duration + (pointBeforePickup ? pointSeconds : 0f))
                return Result.Running;

            if (!IsProductInStock(customer.Product))
            {
                customer.ProductIndex = -1;
                if ((customer.ShoppingStyle == ShoppingStyle.AskWhenMissing ||
                    customer.ShoppingStyle == ShoppingStyle.AskForLocation) && !customer.QuestionAsked)
                {
                    customer.SeekingHelp = true;
                    customer.StepIndex = Array.IndexOf(customer.Sequence, Step.Consider) - 1;
                    return Result.Success;
                }
                string productTag = GetProductTag(customer.Product.category);
                if (CanTakeFromShelf != null && !CanTakeFromShelf(productTag))
                    CustomerLeftWithoutStock?.Invoke(customer.Id, productTag);
                return LeaveWithoutPurchase(customer, checkStock: true);
            }

            GameObject visual = customer.Product.visualPrefab != null ? customer.Product.visualPrefab : productPrefab;
            customer.CarriedProduct = NpcCarriedProduct.Attach(customer.Product.shelfItem, visual,
                customer.Agent.transform, customer.Animation != null ? customer.Animation.RightHand : null,
                customer.Animation);

            ProductPickedUp?.Invoke(customer.Id, GetProductTag(customer.Product.category));
            return Result.Success;
        }

        private Result WaitInLine(AgentRun customer, float elapsed)
        {
            int position = checkoutQueue.ClaimPosition(customer.Id);
            if (position == NpcCheckoutQueue.RegisterPosition)
                return Result.Success;

            customer.Agent.avoidancePriority = Mathf.Clamp(55 + position, 55, 85);
            Result movement = customer.Navigation.MoveTo(customer.Agent, queueSlots[position], elapsed);
            if (movement == Result.Success)
            {
                Transform ahead = position == 0 ? checkout : queueSlots[position - 1];
                if (ahead != null)
                    FaceInteraction(customer.Agent, ahead.position, elapsed);
            }
            return movement == Result.Failure ? Result.Failure : Result.Running;
        }

        private Result CheckOut(AgentRun customer, float elapsed)
        {
            if (!customer.AtCheckoutCounter)
            {
                customer.Agent.avoidancePriority = 12;
                Result movement = customer.Navigation.MoveTo(customer.Agent, checkout, elapsed);
                if (movement != Result.Success)
                {
                    bool arrivedByProximity = false;
                    if (checkout != null)
                    {
                        Vector3 delta = customer.Agent.transform.position - checkout.position;
                        delta.y = 0f;
                        float distXZ = delta.magnitude;
                        Vector3 vel = customer.Agent.velocity;
                        vel.y = 0f;

                        // 계산대 앞 근접 반경 내 진입 또는 다른 손님/플레이어와 끼여 0.65초 이상 정체되면
                        // 계산대 도착으로 인정해 결제 락(데드락)을 방지한다.
                        if (distXZ <= 0.60f)
                        {
                            arrivedByProximity = true;
                        }
                        else if (distXZ <= 1.15f)
                        {
                            if (movement == Result.Failure)
                            {
                                arrivedByProximity = true;
                            }
                            else if (vel.magnitude <= 0.14f)
                            {
                                customer.CheckoutStallSeconds += elapsed;
                                if (customer.CheckoutStallSeconds >= 0.65f)
                                {
                                    arrivedByProximity = true;
                                }
                            }
                            else
                            {
                                customer.CheckoutStallSeconds = 0f;
                            }
                        }
                        else
                        {
                            customer.CheckoutStallSeconds = 0f;
                        }
                    }

                    if (!arrivedByProximity)
                    {
                        return movement;
                    }

                    if (customer.Agent.isOnNavMesh && customer.Agent.hasPath)
                    {
                        customer.Agent.ResetPath();
                    }
                    customer.Navigation.ClearTarget();
                }

                customer.CheckoutStallSeconds = 0f;
                customer.AtCheckoutCounter = true;
                customer.CheckoutWaitSeconds = 0f;
                customer.CheckoutTimedOut = false;
                float minPatience = Mathf.Max(1f, checkoutWaitMinSeconds);
                float maxPatience = Mathf.Max(minPatience, checkoutWaitMaxSeconds);
                customer.CheckoutPatienceSeconds = UnityEngine.Random.Range(minPatience, maxPatience);
            }

            bool isBeingServedExternally = waitForExternalCheckout &&
                pendingCheckoutId == customer.Id &&
                (pendingCheckoutApproved || pendingCheckoutProcessing);
            if (!isBeingServedExternally)
            {
                customer.CheckoutWaitSeconds += elapsed;
            }

            Vector3? lookTarget = GetCheckoutCounterLookTarget();
            if (lookTarget.HasValue)
                FaceInteraction(customer.Agent, lookTarget.Value, elapsed);

            if (checkoutItemSpot != null && customer.CarriedProduct != null && !customer.CarriedProduct.IsOnCounter)
            {
                customer.CarriedProduct.PlaceOnCounter(checkoutItemSpot);
            }

            if (waitForExternalCheckout)
            {
                if (pendingCheckoutId < 0)
                {
                    pendingCheckoutId = customer.Id;
                    pendingCheckoutTag = GetProductTag(customer.Product.category);
                    pendingCheckoutApproved = false;
                    pendingCheckoutProcessing = false;
                }
                if (enableCheckoutWaitTimeout &&
                    pendingCheckoutId == customer.Id &&
                    !pendingCheckoutApproved &&
                    !pendingCheckoutProcessing &&
                    customer.CheckoutPatienceSeconds > 0f &&
                    customer.CheckoutWaitSeconds >= customer.CheckoutPatienceSeconds)
                {
                    return AbandonCheckoutWait(customer);
                }
                if (pendingCheckoutId != customer.Id || !pendingCheckoutApproved)
                    return Result.Running;
                if (!checkoutQueue.TickService(customer.Id, checkoutDuration, checkoutDuration))
                    return Result.Running;
            }
            else if (!checkoutQueue.TickService(customer.Id, elapsed, checkoutDuration))
                return Result.Running;

            ClearCheckoutApproval(customer.Id);
            customer.Agent.avoidancePriority = 35 + customer.Id % 26;
            SuccessfulMockCheckouts++;
            if (customer.CarriedProduct != null)
            {
                if (customer.CarriedProduct.IsOnCounter)
                {
                    customer.CarriedProduct.ReturnToHand(
                        customer.Agent.transform,
                        customer.Animation != null ? customer.Animation.RightHand : null,
                        customer.Animation);
                }

                // Standalone test scenes without a counter spot that borrow a live shelf item still return it to display immediately.
                if (customer.CarriedProduct.ReturnsToDisplay && checkoutItemSpot == null)
                {
                    ReleaseCarriedProduct(customer);
                }
            }
            customer.ProductIndex = -1;
            return Result.Success;
        }

        private void TrimPopulation(List<AgentRun> group, int target)
        {
            if (target <= 0)
            {
                while (group.Count > 0)
                    RemoveAgent(group, group.Count - 1);
                return;
            }

            int nonForcedCount = 0;
            for (int i = 0; i < group.Count; i++)
                if (!group[i].DebugForced) nonForcedCount++;

            for (int i = group.Count - 1; i >= 0 && nonForcedCount > target; i--)
            {
                if (group[i].DebugForced) continue;
                RemoveAgent(group, i);
                nonForcedCount--;
            }
        }

        private void RemoveAgent(List<AgentRun> group, int index)
        {
            AgentRun run = group[index];
            if (seatedCustomer == run) seatedCustomer = null;
            run.Meal?.Release();
            run.Waste?.Release();
            ClearCheckoutApproval(run.Id);
            ReleaseCarriedProduct(run);
            if (run.Role == Role.Customer)
                checkoutQueue.Release(run.Id);
            group.RemoveAt(index);
            Dispose(run.Agent);
            if (run.Role == Role.Customer) CustomerRemoved?.Invoke(run.Id);
        }

        private Result AbandonCheckoutWait(AgentRun customer)
        {
            string timedOutTag = !string.IsNullOrEmpty(pendingCheckoutTag)
                ? pendingCheckoutTag
                : GetProductTag(customer.Product.category);
            float waitedSeconds = customer.CheckoutWaitSeconds;

            ClearCheckoutApproval(customer.Id);
            checkoutQueue.Release(customer.Id);
            ReleaseCarriedProduct(customer);

            customer.AtCheckoutCounter = false;
            customer.CheckoutWaitSeconds = 0f;
            customer.CheckoutStallSeconds = 0f;
            customer.CheckoutPatienceSeconds = 0f;
            customer.CheckoutTimedOut = true;
            customer.ProductIndex = -1;
            customer.Dining = DiningPlan.LeaveImmediately;
            customer.Agent.avoidancePriority = 35 + customer.Id % 26;

            CustomerCheckoutTimedOut?.Invoke(customer.Id, timedOutTag, waitedSeconds);
            return LeaveWithoutPurchase(customer);
        }

        private void ClearCheckoutApproval(int customerId)
        {
            if (pendingCheckoutId != customerId)
                return;

            pendingCheckoutId = -1;
            pendingCheckoutTag = null;
            pendingCheckoutApproved = false;
            pendingCheckoutProcessing = false;
        }

        private static void ReleaseCarriedProduct(AgentRun run)
        {
            run.CarriedProduct?.Release();
            run.CarriedProduct = null;
        }

        private static void Dispose(NavMeshAgent agent)
        {
            if (agent == null)
                return;

            agent.gameObject.SetActive(false);
            Destroy(agent.gameObject);
        }

        private static void SetAgentsStopped(List<AgentRun> group, bool stopped)
        {
            foreach (AgentRun run in group)
            {
                if (run.Agent != null && run.Agent.isOnNavMesh)
                    run.Agent.isStopped = stopped || run.Sitting || run.TrashDisposalSeconds > 0f;
                if (run.Animation != null)
                    run.Animation.SetPaused(stopped);
            }
        }

        private void OnDisable() => ClearActivePopulation();

        private void ClearActivePopulation()
        {
            TrimPopulation(customers, 0);
            TrimPopulation(pedestrians, 0);
            foreach (GameObject waste in tableWaste)
                NpcDiningProp.DestroyVisual(waste);
            tableWaste.Clear();
        }
    }
}
