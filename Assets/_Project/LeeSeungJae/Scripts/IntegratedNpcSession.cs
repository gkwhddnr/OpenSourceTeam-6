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
        private bool? lastPaused;
        private int lastDay;
        private StoreInventoryManager inventory;
        private readonly StoreVisitReviews reviews = new();
        private readonly List<CheckoutWaitSnapshot> checkoutQueue = new();
        private readonly SortedDictionary<string, int> damagedProducts = new();

        internal bool VisitReviewsEnabled => enableVisitReviews && isActiveAndEnabled;

        private void OnEnable()
        {
            foreach (StoreInventoryManager candidate in FindObjectsByType<StoreInventoryManager>())
                if (candidate.gameObject.scene == gameObject.scene) { inventory = candidate; break; }
            if (!enableVisitReviews || ui == null || population == null) return;

            ui.DayStarted += OnReviewDayStarted;
            ui.AppendDaySettlementDetails += OnSettlementDetails;
            population.CustomerEntered += reviews.Enter;
            population.CustomerExited += OnCustomerExited;
            population.CustomerRemoved += reviews.Discard;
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
            }
            if (population != null)
            {
                population.CustomerEntered -= reviews.Enter;
                population.CustomerExited -= OnCustomerExited;
                population.CustomerRemoved -= reviews.Discard;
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
            reviews.BeginDay(day);
            damagedProducts.Clear();
            // Apply before the NPC spawner runs. DayStarted also fires on a day-one retry.
            population.SetDay(day);
            lastDay = day;
            population.SetCustomerArrivalIntervalFactor(reviews.ArrivalIntervalFactor);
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

        private void OnCustomerExited(int id, string wantedTag, bool confirmedStockout, CustomerQuestionResult result)
        {
            VisitReply reply = result switch
            {
                CustomerQuestionResult.Directions => VisitReply.Directions,
                CustomerQuestionResult.Unavailable => VisitReply.Unavailable,
                CustomerQuestionResult.TimedOut => VisitReply.TimedOut,
                _ => VisitReply.None
            };
            reviews.Exit(id, wantedTag, confirmedStockout, reply);
        }

        private void OnSettlementDetails(StringBuilder report)
        {
            reviews.CloseDay();
            string nextTraffic = reviews.ArrivalIntervalFactor < 1f ? "증가" :
                reviews.ArrivalIntervalFactor > 1f ? "감소" : "보통";
            string average = reviews.ReviewCount > 0 ? $"{reviews.Average:0.#}점" : "—";
            report.AppendLine($"손님 평가 {reviews.ReviewCount}건 · 평균 {average} · 주요 감점 {reviews.MainIssue}");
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
            if (inventory == null || !TryCategory(target, out StoreItemCategory category)) return false;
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
            if (ui == null || population == null) return;
            bool paused = ui.CurrentMode != UiScreenMode.InGame || ui.IsPauseMenuOpen ||
                ui.IsSettingsOpen || ui.IsTransitionFading;
            if (lastPaused != paused)
            {
                population.SetPaused(paused);
                lastPaused = paused;
            }
            int day = Mathf.Max(1, ui.CurrentDayNumber);
            if (lastDay != day)
            {
                population.SetDay(day);
                lastDay = day;
            }
        }
    }
}
