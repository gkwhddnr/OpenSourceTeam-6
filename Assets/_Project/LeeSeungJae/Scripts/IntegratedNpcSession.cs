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
        private bool? lastPaused;
        private int lastDay = -1;
        private StoreInventoryManager inventory;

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
