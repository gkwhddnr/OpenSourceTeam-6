using System.Collections.Generic;
using System.Text;
using OpenSourceTeam6.Customers.Unity;
using OpenSourceTeam6.UI.Core;
using OpenSourceTeam6.UI.Unity;
using UnityEngine;

namespace EmployeeVoice
{
    // Keep the team's NPC simulation inactive outside a playable day.
    [DefaultExecutionOrder(100)]
    public sealed class IntegratedNpcSession : MonoBehaviour
    {
        [SerializeField] private StoreUiSessionController ui;
        [SerializeField] private NpcPopulationController population;
        [SerializeField] private bool enableVisitReviews;
        [SerializeField] private bool includeCleanlinessInVisitReviews;
        private bool? lastPaused;
        private int lastDay = -1;
        private StoreInventoryManager inventory;
        private readonly StoreVisitReviews reviews = new();
        private readonly Dictionary<int, double> openingReputationByDay = new();
        private readonly List<CheckoutWaitSnapshot> checkoutQueue = new();
        private readonly SortedDictionary<string, int> damagedProducts = new();

        internal bool VisitReviewsEnabled => enableVisitReviews && isActiveAndEnabled;

        private void Awake()
        {
            if (population != null && (ui == null || ui.CurrentMode != UiScreenMode.InGame))
            {
                population.SetPaused(true);
                population.SetCustomerTarget(0);
                population.SetPedestrianTarget(0);
                lastPaused = true;
                lastDay = -1;
            }
        }

        private void Start()
        {
            EnsureInventory();
            SyncPopulationSessionState();
        }

        private StoreInventoryManager EnsureInventory()
        {
            if (inventory != null) return inventory;
            foreach (StoreInventoryManager candidate in FindObjectsByType<StoreInventoryManager>())
                if (candidate.gameObject.scene == gameObject.scene) { inventory = candidate; break; }
            return inventory;
        }

        private void OnEnable()
        {
            EnsureInventory();
            if (!enableVisitReviews || ui == null || population == null) return;

            ui.DayStarted += OnReviewDayStarted;
            ui.AppendDaySettlementDetails += OnSettlementDetails;
            ui.EventReputationPenaltyRecorded += OnEventReputationPenaltyRecorded;
            population.CustomerEntered += OnCustomerEntered;
            population.CustomerExited += OnCustomerExited;
            population.CustomerRemoved += reviews.Discard;
            population.CustomerCheckoutTimedOut += OnCustomerCheckoutTimedOut;
            if (inventory != null)
            {
                inventory.CustomerItemReserved += reviews.Acquired;
                inventory.CustomerSaleCommitted += OnCustomerSaleCommitted;
            }
        }

        private void OnDisable()
        {
            if (!enableVisitReviews) return;
            if (ui != null)
            {
                ui.DayStarted -= OnReviewDayStarted;
                ui.AppendDaySettlementDetails -= OnSettlementDetails;
                ui.EventReputationPenaltyRecorded -= OnEventReputationPenaltyRecorded;
            }
            if (population != null)
            {
                population.CustomerEntered -= OnCustomerEntered;
                population.CustomerExited -= OnCustomerExited;
                population.CustomerRemoved -= reviews.Discard;
                population.CustomerCheckoutTimedOut -= OnCustomerCheckoutTimedOut;
            }
            if (inventory != null)
            {
                inventory.CustomerItemReserved -= reviews.Acquired;
                inventory.CustomerSaleCommitted -= OnCustomerSaleCommitted;
            }
        }

        private void OnReviewDayStarted()
        {
            int day = ui.CurrentDayNumber;
            if (day <= 1) openingReputationByDay.Clear();
            if (ui.IsReplayingDay && openingReputationByDay.TryGetValue(day, out double startingReputation))
            {
                reviews.RestartDay(day, startingReputation);
                foreach (int recordedDay in new List<int>(openingReputationByDay.Keys))
                    if (recordedDay > day) openingReputationByDay.Remove(recordedDay);
            }
            else
            {
                reviews.BeginDay(day);
                openingReputationByDay[day] = reviews.Reputation;
            }
            damagedProducts.Clear();
            // Apply before the NPC spawner runs. DayStarted also fires on a day-one retry.
            population.SetDay(day);
            lastDay = day;
            population.SetCustomerArrivalIntervalFactor(reviews.ArrivalIntervalFactor);

            if (day <= 1 || !ui.TryGetStoreReputationSnapshotForDay(day, out StoreReputationDaySnapshot existing) || !existing.HasPreviousDayEvaluation)
            {
                ui.UpdateStoreReputationSnapshot(
                    day,
                    new StoreReputationDaySnapshot(
                        hasPreviousDayEvaluation: false,
                        evaluatedPreviousDay: Mathf.Max(0, day - 1),
                        previousDayScore: 0f,
                        previousReviewCount: 0,
                        previousGroupReviewCount: 0,
                        previousEventPenaltyCount: 0,
                        previousEventPenaltyTotal: 0f,
                        previousMainIssue: "없음",
                        currentReputation: (float)reviews.Reputation,
                        arrivalIntervalFactor: reviews.ArrivalIntervalFactor));
            }
        }

        private void OnCustomerSaleCommitted(int id, string itemTag)
        {
            // The queue still holds the customer's wait until the NPC consumes the POS approval.
            population.GetQueueSnapshot(checkoutQueue);
            float? seconds = null;
            foreach (CheckoutWaitSnapshot entry in checkoutQueue)
            {
                if (entry.CustomerId != id) continue;
                seconds = entry.ElapsedSeconds;
                break;
            }
            reviews.Purchase(id, itemTag, seconds);
        }

        private void OnCustomerEntered(int id) => reviews.Enter(id, ReadCurrentDirt(), population.GetCustomerGroupSize(id));

        private float? ReadCurrentDirt()
        {
            if (!includeCleanlinessInVisitReviews || inventory == null) return null;
            StoreDailyEventsController events = inventory.DailyEventsController;
            int trash = events != null ? events.ActiveTrashCount : 0;
            int messy = events != null ? events.ActiveMessyShelfCount : 0;
            float flood = events != null ? events.FloodLevel01 : 0f;
            return StoreVisitReviews.DirtScore(inventory.ActiveSpillCount, trash, messy, flood);
        }

        private void OnCustomerExited(int id, string wantedTag, bool confirmedStockout, CustomerQuestionResult result)
        {
            VisitReply reply = result switch
            {
                CustomerQuestionResult.Directions => VisitReply.Directions,
                CustomerQuestionResult.Unavailable => VisitReply.Unavailable,
                CustomerQuestionResult.TimedOut => VisitReply.TimedOut,
                _ => VisitReply.None
            };
            reviews.Exit(id, wantedTag, confirmedStockout, reply, ReadCurrentDirt());
        }

        private void OnCustomerCheckoutTimedOut(int id, string productTag, float waitedSeconds)
        {
            // 계산 대기 초과로 이탈한 손님은 매대 픽업 이력으로 긍정 평가를 받지 않도록 방문 기록에서 제외하고,
            // StoreUiSessionController.EventReputationPenaltyRecorded 경로의 계산 대기 이탈 평가 감점으로 반영한다.
            reviews.Discard(id);
        }

        private void OnEventReputationPenaltyRecorded(string reason, float penaltyPoints)
        {
            reviews.RecordEventPenalty(reason, penaltyPoints);
        }

        private void OnSettlementDetails(StringBuilder report)
        {
            reviews.CloseDay();
            string nextTraffic = reviews.ArrivalIntervalFactor < 1f ? "증가" :
                reviews.ArrivalIntervalFactor > 1f ? "감소" : "보통";
            double shownAvg = reviews.EventPenaltyCount > 0 ? reviews.EffectiveAverage : reviews.Average;
            string average = reviews.ReviewCount > 0 ? $"{shownAvg:0.#}점" : "—";

            if (ui != null)
            {
                int closedDay = Mathf.Max(1, ui.CurrentDayNumber);
                ui.UpdateStoreReputationSnapshot(
                    closedDay + 1,
                    new StoreReputationDaySnapshot(
                        hasPreviousDayEvaluation: reviews.ReviewCount > 0 || reviews.EventPenaltyCount > 0,
                        evaluatedPreviousDay: closedDay,
                        previousDayScore: (float)shownAvg,
                        previousReviewCount: reviews.ReviewCount,
                        previousGroupReviewCount: reviews.GroupReviewCount,
                        previousEventPenaltyCount: reviews.EventPenaltyCount,
                        previousEventPenaltyTotal: (float)reviews.EventPenaltyTotal,
                        previousMainIssue: reviews.MainIssue,
                        currentReputation: (float)reviews.Reputation,
                        arrivalIntervalFactor: reviews.ArrivalIntervalFactor));
            }

            report.AppendLine($"손님 평가 {reviews.ReviewCount}건 (일행 작성 {reviews.GroupReviewCount}건) · 가중 평균 {average} · 주요 감점 {reviews.MainIssue}");
            if (reviews.EventPenaltyCount > 0)
            {
                report.AppendLine($"매장 평가 감점 {reviews.EventPenaltyCount}건 ({reviews.TopEventPenaltyReason})");
            }
            report.AppendLine($"매장 평판 {reviews.Reputation:0.#}점 · 다음 영업일 손님 유입 {nextTraffic}");
            if (damagedProducts.Count == 0) return;
            report.AppendLine("진열 중 상품 파손");
            foreach (var entry in damagedProducts)
                report.AppendLine($"  {entry.Key} {entry.Value}개");
        }

        // The team inventory currently tracks counts, not a separate storeroom or shelf visuals.
        public bool TryRestock(string target, out string itemName)
        {
            itemName = null;
            if (EnsureInventory() == null || !TryCategory(target, out StoreItemCategory category)) return false;
            StoreItemRecord chosen = null;
            foreach (StoreItemRecord item in inventory.Ledger.Items)
                if (item.Category == category && (chosen == null || item.CurrentStock < chosen.CurrentStock))
                    chosen = item;
            if (chosen == null || !inventory.RecordRestock(chosen.ItemId, 3)) return false;
            itemName = chosen.DisplayName;
            return true;
        }

        internal bool TryDamageRestock(string target, out string itemName)
        {
            itemName = null;
            if (!VisitReviewsEnabled || inventory == null || !TryCategory(target, out StoreItemCategory category)) return false;
            StoreItemRecord chosen = null;
            foreach (StoreItemRecord item in inventory.Ledger.Items)
                if (item.Category == category && item.CurrentStock > 0 &&
                    (chosen == null || item.CurrentStock < chosen.CurrentStock))
                    chosen = item;
            if (chosen == null || !inventory.TryDamageStock(chosen.ItemId, out StoreItemRecord damaged)) return false;
            itemName = damaged.DisplayName;
            damagedProducts.TryGetValue(itemName, out int quantity);
            damagedProducts[itemName] = quantity + 1;
            return true;
        }

        public bool TryResolveMostNeededRestockTarget(out string targetCode)
        {
            targetCode = null;
            if (EnsureInventory() == null || !inventory.TryResolveMostNeededRestockCategory(out StoreItemCategory category))
                return false;

            targetCode = ToTargetCode(category);
            return !string.IsNullOrEmpty(targetCode);
        }

        public bool HasActiveSpill =>
            EnsureInventory() != null &&
            (inventory.ActiveSpillCount > 0 || (inventory.DailyEventsController != null && inventory.DailyEventsController.HasAnyCleanableEvent));

        public bool TryGetNearestCleanTarget(Vector3 fromPosition, out Vector3 cleanPosition, out int spillId)
        {
            cleanPosition = Vector3.zero;
            spillId = -1;
            if (EnsureInventory() == null) return false;

            bool hasSpill = inventory.TryGetNearestSpillPosition(fromPosition, out Vector3 spillPos, out int floorSpillId);
            Vector3 eventPos = Vector3.zero;
            int encodedEventId = -1;
            bool hasEventClean = inventory.DailyEventsController != null &&
                                 inventory.DailyEventsController.TryGetNearestCleanableEvent(fromPosition, out eventPos, out encodedEventId);

            if (hasSpill && hasEventClean)
            {
                if ((spillPos - fromPosition).sqrMagnitude <= (eventPos - fromPosition).sqrMagnitude)
                {
                    cleanPosition = spillPos;
                    spillId = floorSpillId;
                }
                else
                {
                    cleanPosition = eventPos;
                    spillId = encodedEventId;
                }
                return true;
            }

            if (hasSpill)
            {
                cleanPosition = spillPos;
                spillId = floorSpillId;
                return true;
            }

            if (hasEventClean)
            {
                cleanPosition = eventPos;
                spillId = encodedEventId;
                return true;
            }

            return false;
        }

        public bool HasActiveCustomerQuestion()
        {
            if (EnsureInventory() == null) return false;
            StoreCustomerQuestionController questionCtrl = inventory.CustomerQuestionController;
            return questionCtrl != null && questionCtrl.HasPendingQuestion;
        }

        /// <summary>
        /// LLM이 EVENT 인텐트로 분류한 대상(target)을 현재 매장에서 실제 활성화된 이벤트 좌표와 액션 ID로 변환한다.
        /// 키워드 매칭이 아니라 AI가 판단한 target을 받아 이동/처리할 대상만 연결한다.
        /// </summary>
        public bool TryResolveClassifiedEvent(
            string eventTarget,
            Vector3 employeePos,
            out Vector3 targetPos,
            out int encodedActionId,
            out string notActiveMessage)
        {
            targetPos = Vector3.zero;
            encodedActionId = -1;
            notActiveMessage = "현재 해당 돌발 이벤트가 발생해 있지 않습니다.";
            if (string.IsNullOrWhiteSpace(eventTarget) || EnsureInventory() == null) return false;

            if (eventTarget == "GUIDE_CUSTOMER")
            {
                StoreCustomerQuestionController questionCtrl = inventory.CustomerQuestionController;
                if (questionCtrl == null ||
                    !questionCtrl.TryGetNearestPendingQuestionForEmployee(employeePos, out Vector3 approachPos, out int questionCustomerId))
                {
                    notActiveMessage = "현재 상품 위치를 물어보는 손님이 없습니다.";
                    return false;
                }
                targetPos = approachPos;
                encodedActionId = 70000 + questionCustomerId;
                return true;
            }

            StoreDailyEventsController events = inventory.DailyEventsController;
            if (events == null) return false;

            switch (eventTarget)
            {
                case "CALL_POLICE":
                    if (!events.CanReportArsonist)
                    {
                        notActiveMessage = events.IsPoliceHandlingArsonist
                            ? "이미 112 신고가 접수되어 경찰이 출동 중입니다."
                            : "현재 신고할 방화범이 없습니다.";
                        return false;
                    }
                    // 알바는 카운터 전화기로 뛰어가지 않고 현재 자리에서 휴대폰으로 바로 112에 신고한다.
                    targetPos = employeePos;
                    encodedActionId = 60000;
                    return true;

                case "CATCH_THIEF":
                    if (!events.HasShoplifter || !events.TryGetShoplifterPosition(out Vector3 thiefPos))
                    {
                        notActiveMessage = "현재 매장 안에 붙잡을 도둑이 없습니다.";
                        return false;
                    }
                    targetPos = thiefPos;
                    encodedActionId = 40000;
                    return true;

                case "DRAIN_FLOOD":
                    if (!events.IsRainStormActive && events.FloodLevel01 <= 0.01f)
                    {
                        notActiveMessage = "현재 배수구에서 뺄 물이 없습니다.";
                        return false;
                    }
                    targetPos = events.GetFloorDrainPosition();
                    encodedActionId = 30000;
                    return true;

                case "CIGARETTE":
                    if (!events.HasCigaretteOrder)
                    {
                        notActiveMessage = "현재 담배를 주문한 손님이 없습니다.";
                        return false;
                    }
                    targetPos = events.GetCigaretteEmployeePosition();
                    encodedActionId = 50000;
                    return true;

                case "MESSY_SHELF":
                    if (!events.TryGetNearestMessyShelf(employeePos, out Vector3 shelfPos, out int shelfActionId))
                    {
                        notActiveMessage = "현재 어지러진 매대가 없습니다.";
                        return false;
                    }
                    targetPos = shelfPos;
                    encodedActionId = shelfActionId;
                    return true;

                case "DINING_TRASH":
                    if (!events.TryGetNearestDiningTrash(employeePos, out Vector3 trashPos, out int trashActionId))
                    {
                        notActiveMessage = "현재 취식 테이블에 치울 쓰레기가 없습니다.";
                        return false;
                    }
                    targetPos = trashPos;
                    encodedActionId = trashActionId;
                    return true;

                default:
                    return false;
            }
        }

        public bool TryGetActiveArsonistPosition(out Vector3 arsonistPos)
        {
            arsonistPos = Vector3.zero;
            if (EnsureInventory() == null || inventory.DailyEventsController == null) return false;
            return inventory.DailyEventsController.TryGetArsonistPosition(out arsonistPos);
        }

        public bool TryCompleteClean(int spillId, Vector3 employeePosition, out int remainingSpills)
        {
            remainingSpills = 0;
            if (EnsureInventory() == null) return false;

            if (spillId >= 70000)
            {
                StoreCustomerQuestionController questionCtrl = inventory.CustomerQuestionController;
                NpcEmployeeAnimation empAnim = FindAnyObjectByType<NpcEmployeeAnimation>();
                return questionCtrl != null &&
                       questionCtrl.TryCompleteQuestionByEmployee(spillId - 70000, employeePosition, empAnim);
            }

            StoreDailyEventsController events = inventory.DailyEventsController;
            if (events != null)
            {
                if (spillId == 60000)
                {
                    return events.TryCallPoliceForArsonistByEmployee();
                }
                if (spillId == 40000)
                {
                    return events.TryCatchShoplifter(byEmployee: true);
                }
                if (spillId == 30000)
                {
                    return events.DrainFloodWater(byEmployee: true);
                }
                if (spillId == 50000)
                {
                    return events.TryCompleteCigaretteByEmployee();
                }
                if (spillId >= 10000)
                {
                    bool done = events.TryCompleteCleanableEventByEmployee(spillId);
                    remainingSpills = inventory.ActiveSpillCount + events.ActiveTrashCount + events.ActiveMessyShelfCount;
                    return done;
                }
            }

            return inventory.TryCleanSpillByEmployee(spillId, employeePosition, out remainingSpills);
        }

        public bool UpdateEmployeeSpillCleaning(int spillId, Vector3 employeePosition, float progress01, bool isCleaning)
        {
            if (EnsureInventory() == null) return false;
            return inventory.UpdateEmployeeSpillCleaning(spillId, employeePosition, progress01, isCleaning);
        }

        public void SetEmployeeSweepAudioActive(bool active)
        {
            if (EnsureInventory() == null) return;
            inventory.SetEmployeeSweepAudioActive(active);
        }

        private static string ToTargetCode(StoreItemCategory category)
        {
            switch (category)
            {
                case StoreItemCategory.Drink: return "WALK_IN";
                case StoreItemCategory.Snack: return "SNACK";
                case StoreItemCategory.Ramen: return "RAMEN";
                case StoreItemCategory.Daily: return "DAILY_GOODS";
                case StoreItemCategory.IceCream: return "ICE_CREAM";
                case StoreItemCategory.FreshFood: return "HOT_FOOD";
                default: return null;
            }
        }

        private static bool TryCategory(string target, out StoreItemCategory category)
        {
            switch (target)
            {
                case "SNACK": category = StoreItemCategory.Snack; return true;
                case "RAMEN": category = StoreItemCategory.Ramen; return true;
                case "DAILY_GOODS": category = StoreItemCategory.Daily; return true;
                case "ICE_CREAM": category = StoreItemCategory.IceCream; return true;
                case "WALK_IN": category = StoreItemCategory.Drink; return true;
                case "HOT_FOOD": category = StoreItemCategory.FreshFood; return true;
                default: category = default; return false;
            }
        }

        private void Update()
        {
            SyncPopulationSessionState();
        }

        private void SyncPopulationSessionState()
        {
            if (ui == null || population == null) return;
            bool isInGame = ui.CurrentMode == UiScreenMode.InGame;
            bool paused = !isInGame || ui.IsPauseMenuOpen ||
                ui.IsSettingsOpen || ui.IsTransitionFading;
            if (lastPaused != paused)
            {
                population.SetPaused(paused);
                lastPaused = paused;
            }

            if (!isInGame)
            {
                if (population.CustomerTarget != 0 || population.PedestrianTarget != 0 || lastDay != -1)
                {
                    population.SetCustomerTarget(0);
                    population.SetPedestrianTarget(0);
                    lastDay = -1;
                }
                return;
            }

            int day = Mathf.Max(1, ui.CurrentDayNumber);
            if (lastDay != day)
            {
                population.SetDay(day);
                lastDay = day;
            }
        }

        public bool TryGetRestockPlacement(string target, Vector3 aislePosition, out NpcStockPlacement placement)
        {
            placement = default;
            return inventory != null && TryCategory(target, out StoreItemCategory category) &&
                inventory.TryGetRestockPlacement(category, aislePosition, out placement);
        }
    }
}
