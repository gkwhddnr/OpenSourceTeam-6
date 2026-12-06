using System;
using OpenSourceTeam6.Customers.Unity;
using OpenSourceTeam6.UI.Core;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace OpenSourceTeam6.UI.Unity
{
    using Time = UnityEngine.Time;

    /// <summary>
    /// [F8] 키로 열고 닫는 일차/이벤트 즉시 디버깅 컨트롤러.
    /// 1일차부터 반복 플레이할 필요 없이 1~7일차 즉시 점프, 각 이벤트 강제 발동,
    /// 자동 이벤트 ON/OFF, 매출 추가, 일차 마감 및 방화범 엔딩 테스트를 지원한다.
    /// </summary>
    public sealed class StoreDayEventDebugController : MonoBehaviour
    {
        [Header("Debug Controller Settings")]
        [SerializeField] private bool showCornerHintBadge = true;
        [SerializeField, Range(1, 7)] private int inspectorTargetDay = 2;

        private StoreUiSessionController uiController;
        private StoreInventoryManager inventoryManager;
        private StoreDailyEventsController dailyEvents;
        private NpcPopulationController npcPopulation;

        private GameObject debugCanvasObj;
        private GameObject hintBadgeObj;
        private GameObject panelRootObj;
        private Text statusText;
        private Text daySummaryText;
        private Text autoToggleButtonText;
        private Text auditorToggleButtonText;
        private readonly Button[] dayButtons = new Button[DailyEventRules.MaxCampaignDays];
        private readonly Image[] dayButtonImages = new Image[DailyEventRules.MaxCampaignDays];

        private bool isPanelOpen;
        private IDisposable modalLockLease;
        private float nextStatusRefreshTime;

        private void OnDisable()
        {
            ClosePanel();
        }

        private void OnDestroy()
        {
            ClosePanel();
            if (debugCanvasObj != null)
            {
                Destroy(debugCanvasObj);
                debugCanvasObj = null;
            }
        }

        private void Update()
        {
            ResolveDependencies();
            EnsureDebugUi();

            if (hintBadgeObj != null && hintBadgeObj.activeSelf != showCornerHintBadge)
            {
                hintBadgeObj.SetActive(showCornerHintBadge);
            }

            bool isTransitionLocked = uiController != null &&
                                      (uiController.IsTransitionFading ||
                                       uiController.IsOnboardingBlocking ||
                                       StoreStartupLoadingWarmup.IsWarmingUp);
            if (isTransitionLocked)
            {
                if (isPanelOpen) ClosePanel();
                return;
            }

            Keyboard kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.f8Key.wasPressedThisFrame)
                {
                    TogglePanel();
                }
                else if (isPanelOpen && kb.escapeKey.wasPressedThisFrame)
                {
                    ClosePanel();
                }
            }

            if (isPanelOpen && Time.unscaledTime >= nextStatusRefreshTime)
            {
                nextStatusRefreshTime = Time.unscaledTime + 0.2f;
                RefreshStatusView();
            }
        }

        public void TogglePanel()
        {
            if (isPanelOpen) ClosePanel();
            else OpenPanel();
        }

        public void OpenPanel()
        {
            ResolveDependencies();
            if (uiController != null &&
                (uiController.IsTransitionFading ||
                 uiController.IsOnboardingBlocking ||
                 StoreStartupLoadingWarmup.IsWarmingUp))
            {
                return;
            }
            EnsureDebugUi();
            if (panelRootObj == null || isPanelOpen) return;

            isPanelOpen = true;
            panelRootObj.SetActive(true);
            if (modalLockLease == null && uiController != null)
            {
                modalLockLease = uiController.AcquireExternalModalLock("DayEventDebugPanel");
            }
            RefreshStatusView();
        }

        public void ClosePanel()
        {
            isPanelOpen = false;
            if (panelRootObj != null)
            {
                panelRootObj.SetActive(false);
            }

            if (modalLockLease != null)
            {
                modalLockLease.Dispose();
                modalLockLease = null;
            }
        }

        [ContextMenu("Debug/Jump To Inspector Target Day")]
        public void DebugJumpToInspectorDay()
        {
            JumpToDay(inspectorTargetDay);
        }

        [ContextMenu("Debug/Trigger Floor Spill (Day 2)")]
        public void DebugTriggerFloorSpill() => TriggerEventSafe(DailyEventType.FloorSpill, autoClose: false);

        [ContextMenu("Debug/Trigger Cigarette Order (Day 3)")]
        public void DebugTriggerCigarette() => TriggerEventSafe(DailyEventType.CigaretteOrder, autoClose: false);

        [ContextMenu("Debug/Trigger Dining Trash (Day 4)")]
        public void DebugTriggerDiningTrash() => TriggerEventSafe(DailyEventType.DiningTrash, autoClose: false);

        [ContextMenu("Debug/Trigger Messy Shelf (Day 4)")]
        public void DebugTriggerMessyShelf() => TriggerEventSafe(DailyEventType.MessyShelf, autoClose: false);

        [ContextMenu("Debug/Trigger Rain Flooding (Day 5)")]
        public void DebugTriggerRainFlooding() => TriggerEventSafe(DailyEventType.RainFlooding, autoClose: false);

        [ContextMenu("Debug/Trigger Shoplifter (Day 6)")]
        public void DebugTriggerShoplifter() => TriggerEventSafe(DailyEventType.Shoplifter, autoClose: true);

        [ContextMenu("Debug/Trigger Arsonist (Day 6)")]
        public void DebugTriggerArsonist() => TriggerEventSafe(DailyEventType.Arsonist, autoClose: true);

        [ContextMenu("Debug/Toggle HQ Auditor (Day 7)")]
        public void DebugToggleAuditor() => TriggerEventSafe(DailyEventType.HqAuditor, autoClose: false);

        [ContextMenu("Debug/Spawn Question Customer")]
        public void DebugSpawnQuestionCustomer() => SpawnQuestionCustomer(preferPlayer: null);

        private void SpawnQuestionCustomer(bool? preferPlayer)
        {
            ResolveDependencies();
            if (uiController == null) return;

            if (uiController.CurrentMode != UiScreenMode.InGame)
            {
                uiController.JumpToDayForDebug(1);
                ResolveDependencies();
            }

            inventoryManager?.EnsureCustomerQuestionController();
            if (npcPopulation == null)
            {
                npcPopulation = FindAnyObjectByType<NpcPopulationController>();
            }

            if (npcPopulation != null && npcPopulation.TrySpawnQuestionCustomer(preferPlayer))
            {
                string targetLabel = !preferPlayer.HasValue
                    ? "자동(가까운 대상)"
                    : (preferPlayer.Value ? "사장님" : "알바생");
                uiController.PushCommandFeedback(
                    new VoiceCommandFeedback(
                        CommandFeedbackKind.Info,
                        string.Empty,
                        "DEBUG_QUESTION_CUSTOMER",
                        $"[디버그] 질문 손님({targetLabel} 문의)이 매장 밖에서 입장합니다!"),
                    playFeedbackSfx: false);
                ClosePanel();
            }
            RefreshStatusView();
        }

        private void JumpToDay(int dayNumber)
        {
            ResolveDependencies();
            if (uiController == null) return;
            uiController.JumpToDayForDebug(dayNumber);
            RefreshStatusView();
        }

        private void TriggerEventSafe(DailyEventType eventType, bool autoClose)
        {
            ResolveDependencies();
            if (uiController == null) return;

            if (uiController.CurrentMode != UiScreenMode.InGame)
            {
                int unlockDay = DailyEventRules.GetUnlockDay(eventType);
                uiController.JumpToDayForDebug(unlockDay);
                ResolveDependencies();
            }

            if (dailyEvents == null && inventoryManager != null)
            {
                dailyEvents = inventoryManager.EnsureDailyEventsController();
            }

            dailyEvents?.TriggerEvent(eventType);
            RefreshStatusView();
            if (autoClose)
            {
                ClosePanel();
            }
        }

        private void AddDebugFlood()
        {
            ResolveDependencies();
            if (uiController != null && uiController.CurrentMode != UiScreenMode.InGame)
            {
                uiController.JumpToDayForDebug(5);
                ResolveDependencies();
            }
            if (dailyEvents == null && inventoryManager != null)
            {
                dailyEvents = inventoryManager.EnsureDailyEventsController();
            }
            dailyEvents?.AddDebugFloodLevel(0.35f);
            RefreshStatusView();
        }

        private void ToggleAutoEvents()
        {
            ResolveDependencies();
            if (dailyEvents == null && inventoryManager != null)
            {
                dailyEvents = inventoryManager.EnsureDailyEventsController();
            }
            if (dailyEvents != null)
            {
                dailyEvents.AutoEventsEnabled = !dailyEvents.AutoEventsEnabled;
            }
            RefreshStatusView();
        }

        private void ClearAllEvents()
        {
            ResolveDependencies();
            dailyEvents?.ClearAllActiveEvents(restoreRainAndCustomers: true);
            RefreshStatusView();
        }

        private void AddDebugRevenue()
        {
            ResolveDependencies();
            if (inventoryManager == null) return;
            inventoryManager.RecordBonusSaleWon("debug_bonus", "디버그 테스트 매출", 10000);
            RefreshStatusView();
        }

        private void FinishDayImmediately()
        {
            ResolveDependencies();
            if (uiController == null || uiController.CurrentMode != UiScreenMode.InGame) return;
            ClosePanel();
            uiController.CompleteDayAndShowSettlement(uiController.CurrentEmployeeStress);
        }

        private void PreviewEnding(StoreEndingType endingType)
        {
            ResolveDependencies();
            if (uiController == null) return;
            ClosePanel();
            uiController.TriggerSpecialEnding(endingType);
        }

        private void ResolveDependencies()
        {
            if (uiController == null) uiController = GetComponent<StoreUiSessionController>() ?? FindAnyObjectByType<StoreUiSessionController>();
            if (inventoryManager == null) inventoryManager = FindAnyObjectByType<StoreInventoryManager>();
            if (npcPopulation == null) npcPopulation = FindAnyObjectByType<NpcPopulationController>();
            if (dailyEvents == null)
            {
                dailyEvents = FindAnyObjectByType<StoreDailyEventsController>();
                if (dailyEvents == null && inventoryManager != null)
                {
                    dailyEvents = inventoryManager.EnsureDailyEventsController();
                }
            }
        }

        private void RefreshStatusView()
        {
            int curDay = uiController != null ? DailyEventRules.ClampDay(uiController.CurrentDayNumber) : 1;
            bool inGame = uiController != null && uiController.CurrentMode == UiScreenMode.InGame;

            for (int i = 0; i < dayButtonImages.Length; i++)
            {
                if (dayButtonImages[i] == null) continue;
                bool selected = inGame && (i + 1) == curDay;
                dayButtonImages[i].color = selected
                    ? new Color(0.10f, 0.62f, 0.52f, 1f)
                    : new Color(0.20f, 0.24f, 0.34f, 1f);
            }

            if (daySummaryText != null)
            {
                string modeLabel = uiController != null ? uiController.CurrentMode.ToString() : "Unknown";
                daySummaryText.text = $"현재 화면: {modeLabel}  |  {DailyEventRules.BuildDayFeatureSummary(curDay)}";
            }

            if (autoToggleButtonText != null)
            {
                bool autoOn = dailyEvents == null || dailyEvents.AutoEventsEnabled;
                autoToggleButtonText.text = autoOn ? "자동 이벤트: ON" : "자동 이벤트: OFF";
            }

            if (auditorToggleButtonText != null)
            {
                bool audOn = dailyEvents != null && dailyEvents.IsAuditorActive;
                auditorToggleButtonText.text = audOn ? "[7일] 감사관 끄기 (ON)" : "[7일] 감사관 켜기 (OFF)";
            }

            if (statusText != null)
            {
                int activeCount = dailyEvents != null ? dailyEvents.ActiveTotalEventCount : 0;
                int floodPct = dailyEvents != null ? Mathf.RoundToInt(dailyEvents.FloodLevel01 * 100f) : 0;
                float timeScale = dailyEvents != null ? dailyEvents.TimeLimitScale : 1f;
                float penMult = dailyEvents != null ? dailyEvents.PenaltyMultiplier : 1f;
                int revenue = inventoryManager != null ? inventoryManager.TodayRevenueWon : 0;
                statusText.text =
                    $"활성 이벤트: {activeCount}건  |  침수: {floodPct}%  |  제한시간 배율: {timeScale:0.0}x  |  패널티: {penMult:0.0}x  |  당일 매출: {revenue:N0}원";
            }
        }

        private void EnsureDebugUi()
        {
            if (debugCanvasObj != null) return;

            Font uiFont = ResolveUiFont();

            debugCanvasObj = new GameObject("Store_DayEventDebugCanvas");
            Canvas canvas = debugCanvasObj.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 190;
            CanvasScaler scaler = debugCanvasObj.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            debugCanvasObj.AddComponent<GraphicRaycaster>();

            // Corner hint badge ([F8] 일차·이벤트 디버그)
            hintBadgeObj = new GameObject("DebugHintBadge", typeof(RectTransform), typeof(Image), typeof(Button));
            hintBadgeObj.transform.SetParent(debugCanvasObj.transform, false);
            Image hintBg = hintBadgeObj.GetComponent<Image>();
            hintBg.color = new Color(0.06f, 0.09f, 0.14f, 0.72f);
            RectTransform hintRt = hintBadgeObj.GetComponent<RectTransform>();
            hintRt.anchorMin = new Vector2(1f, 0f);
            hintRt.anchorMax = new Vector2(1f, 0f);
            hintRt.pivot = new Vector2(1f, 0f);
            hintRt.anchoredPosition = new Vector2(-18f, 14f);
            hintRt.sizeDelta = new Vector2(236f, 34f);

            Button hintBtn = hintBadgeObj.GetComponent<Button>();
            hintBtn.onClick.AddListener(TogglePanel);

            Text hintTxt = CreateLabel("HintLabel", hintBadgeObj.transform, uiFont, "[F8] 일차·이벤트 디버그", 15, Color.white, TextAnchor.MiddleCenter);
            Stretch(hintTxt.rectTransform, 0f, 0f, 0f, 0f);

            // Main Debug Panel
            panelRootObj = new GameObject("DayEventDebugPanel", typeof(RectTransform), typeof(Image));
            panelRootObj.transform.SetParent(debugCanvasObj.transform, false);
            Image panelBg = panelRootObj.GetComponent<Image>();
            panelBg.color = new Color(0.07f, 0.09f, 0.14f, 0.94f);
            RectTransform panelRt = panelRootObj.GetComponent<RectTransform>();
            panelRt.anchorMin = new Vector2(0.5f, 0.5f);
            panelRt.anchorMax = new Vector2(0.5f, 0.5f);
            panelRt.pivot = new Vector2(0.5f, 0.5f);
            panelRt.anchoredPosition = Vector2.zero;
            panelRt.sizeDelta = new Vector2(880f, 650f);

            // Title bar
            Text title = CreateLabel("Title", panelRootObj.transform, uiFont, "일차 · 이벤트 디버그 컨트롤러  (F8 / Esc 닫기)", 22, new Color(0.32f, 0.94f, 0.80f, 1f), TextAnchor.MiddleLeft);
            SetAnchoredRect(title.rectTransform, new Vector2(24f, -18f), new Vector2(680f, 36f));

            CreatePanelButton(panelRootObj.transform, uiFont, "닫기 (F8)", new Vector2(742f, -18f), new Vector2(114f, 36f), new Color(0.58f, 0.18f, 0.22f, 1f), ClosePanel);

            daySummaryText = CreateLabel("DaySummary", panelRootObj.transform, uiFont, "", 16, new Color(0.95f, 0.88f, 0.54f, 1f), TextAnchor.MiddleLeft);
            SetAnchoredRect(daySummaryText.rectTransform, new Vector2(24f, -62f), new Vector2(832f, 28f));

            // Section 1: Day Jump (1~7)
            Text sec1 = CreateLabel("Sec1", panelRootObj.transform, uiFont, "1) 일차 즉시 점프 (1~7일차 · 누적 +α 이벤트 즉시 활성화)", 16, new Color(0.76f, 0.84f, 0.96f, 1f), TextAnchor.MiddleLeft);
            SetAnchoredRect(sec1.rectTransform, new Vector2(24f, -98f), new Vector2(832f, 24f));

            float dayBtnW = 112f;
            float dayGap = 8f;
            for (int d = 1; d <= DailyEventRules.MaxCampaignDays; d++)
            {
                int capturedDay = d;
                float x = 24f + (d - 1) * (dayBtnW + dayGap);
                Button b = CreatePanelButton(
                    panelRootObj.transform,
                    uiFont,
                    $"{d}일차",
                    new Vector2(x, -128f),
                    new Vector2(dayBtnW, 44f),
                    new Color(0.20f, 0.24f, 0.34f, 1f),
                    () => JumpToDay(capturedDay));
                dayButtons[d - 1] = b;
                dayButtonImages[d - 1] = b.GetComponent<Image>();
            }

            // Section 2: Quick Utility Controls
            float utilW = 200f;
            float utilGap = 10f;
            Button autoBtn = CreatePanelButton(panelRootObj.transform, uiFont, "자동 이벤트: ON", new Vector2(24f, -184f), new Vector2(utilW, 40f), new Color(0.18f, 0.34f, 0.44f, 1f), ToggleAutoEvents);
            autoToggleButtonText = autoBtn.GetComponentInChildren<Text>(true);

            CreatePanelButton(panelRootObj.transform, uiFont, "활성 이벤트 초기화", new Vector2(24f + (utilW + utilGap) * 1f, -184f), new Vector2(utilW, 40f), new Color(0.32f, 0.28f, 0.36f, 1f), ClearAllEvents);
            CreatePanelButton(panelRootObj.transform, uiFont, "매출 +10,000원", new Vector2(24f + (utilW + utilGap) * 2f, -184f), new Vector2(utilW, 40f), new Color(0.14f, 0.46f, 0.32f, 1f), AddDebugRevenue);
            CreatePanelButton(panelRootObj.transform, uiFont, "현재 일차 즉시 마감", new Vector2(24f + (utilW + utilGap) * 3f, -184f), new Vector2(utilW, 40f), new Color(0.56f, 0.36f, 0.14f, 1f), FinishDayImmediately);

            // Section 3: Force Trigger Each Event (Day 2 ~ Day 7)
            Text sec2 = CreateLabel("Sec2", panelRootObj.transform, uiFont, "2) 일차별 이벤트 즉시 강제 발동 (모든 NPC 이벤트는 매장 밖 입장 → 이벤트 → 퇴장 흐름으로 진행)", 16, new Color(0.76f, 0.84f, 0.96f, 1f), TextAnchor.MiddleLeft);
            SetAnchoredRect(sec2.rectTransform, new Vector2(24f, -240f), new Vector2(832f, 24f));

            float evW = 268f;
            float evGap = 14f;
            // Row A (Day 2, 3, 4-A)
            CreatePanelButton(panelRootObj.transform, uiFont, "[2일] 바닥 오염 손님 입장", new Vector2(24f, -272f), new Vector2(evW, 48f), new Color(0.42f, 0.30f, 0.16f, 1f), () => TriggerEventSafe(DailyEventType.FloorSpill, autoClose: false));
            CreatePanelButton(panelRootObj.transform, uiFont, "[3일] 담배 손님 입장", new Vector2(24f + (evW + evGap) * 1f, -272f), new Vector2(evW, 48f), new Color(0.18f, 0.38f, 0.58f, 1f), () => TriggerEventSafe(DailyEventType.CigaretteOrder, autoClose: true));
            CreatePanelButton(panelRootObj.transform, uiFont, "[4일] 취식 손님 입장", new Vector2(24f + (evW + evGap) * 2f, -272f), new Vector2(evW, 48f), new Color(0.22f, 0.46f, 0.28f, 1f), () => TriggerEventSafe(DailyEventType.DiningTrash, autoClose: false));

            // Row B (Day 4-B, 5-A, 5-B)
            CreatePanelButton(panelRootObj.transform, uiFont, "[4일] 진상 손님 입장", new Vector2(24f, -330f), new Vector2(evW, 48f), new Color(0.46f, 0.20f, 0.56f, 1f), () => TriggerEventSafe(DailyEventType.MessyShelf, autoClose: false));
            CreatePanelButton(panelRootObj.transform, uiFont, "[5일] 폭우 · 침수 시작", new Vector2(24f + (evW + evGap) * 1f, -330f), new Vector2(evW, 48f), new Color(0.14f, 0.40f, 0.66f, 1f), () => TriggerEventSafe(DailyEventType.RainFlooding, autoClose: false));
            CreatePanelButton(panelRootObj.transform, uiFont, "[5일] 침수 수위 +35%", new Vector2(24f + (evW + evGap) * 2f, -330f), new Vector2(evW, 48f), new Color(0.10f, 0.30f, 0.52f, 1f), AddDebugFlood);

            // Row C (Day 6-A, 6-B, 7 + Arsonist Ending)
            CreatePanelButton(panelRootObj.transform, uiFont, "[6일] 도둑 손님 침입!", new Vector2(24f, -388f), new Vector2(evW, 48f), new Color(0.68f, 0.16f, 0.18f, 1f), () => TriggerEventSafe(DailyEventType.Shoplifter, autoClose: true));
            CreatePanelButton(panelRootObj.transform, uiFont, "[6일] 방화범 침입! (112)", new Vector2(24f + (evW + evGap) * 1f, -388f), new Vector2(evW, 48f), new Color(0.78f, 0.26f, 0.08f, 1f), () => TriggerEventSafe(DailyEventType.Arsonist, autoClose: true));

            Button audBtn = CreatePanelButton(panelRootObj.transform, uiFont, "[7일] 감사관 켜기 (OFF)", new Vector2(24f + (evW + evGap) * 2f, -388f), new Vector2(evW, 48f), new Color(0.32f, 0.26f, 0.52f, 1f), () => TriggerEventSafe(DailyEventType.HqAuditor, autoClose: false));
            auditorToggleButtonText = audBtn.GetComponentInChildren<Text>(true);

            // Row D (상시 질문 손님 유형 테스트)
            CreatePanelButton(panelRootObj.transform, uiFont, "[질문] 손님 입장 (사장 문의)", new Vector2(24f, -446f), new Vector2(evW, 48f), new Color(0.12f, 0.44f, 0.56f, 1f), () => SpawnQuestionCustomer(preferPlayer: true));
            CreatePanelButton(panelRootObj.transform, uiFont, "[질문] 손님 입장 (알바 문의)", new Vector2(24f + (evW + evGap) * 1f, -446f), new Vector2(evW, 48f), new Color(0.16f, 0.48f, 0.42f, 1f), () => SpawnQuestionCustomer(preferPlayer: false));
            CreatePanelButton(panelRootObj.transform, uiFont, "[질문] 손님 입장 (자동)", new Vector2(24f + (evW + evGap) * 2f, -446f), new Vector2(evW, 48f), new Color(0.24f, 0.36f, 0.54f, 1f), () => SpawnQuestionCustomer(preferPlayer: null));

            // Section 4: 3D Ending Cinematics Quick Preview
            Text sec3 = CreateLabel("Sec3", panelRootObj.transform, uiFont, "3) 3D 시네마틱 엔딩 즉시 미리보기  ([1/2/3] 카메라 전환 · [Space] 자동/수동 · [R] 다시 재생)", 16, new Color(0.98f, 0.86f, 0.56f, 1f), TextAnchor.MiddleLeft);
            SetAnchoredRect(sec3.rectTransform, new Vector2(24f, -510f), new Vector2(832f, 24f));

            float endW = 160f;
            float endGap = 8f;
            CreatePanelButton(panelRootObj.transform, uiFont, "진엔딩 (억만장자)", new Vector2(24f, -540f), new Vector2(endW, 44f), new Color(0.68f, 0.50f, 0.12f, 1f), () => PreviewEnding(StoreEndingType.NormalEnding1_SuccessLowStress));
            CreatePanelButton(panelRootObj.transform, uiFont, "고독한 성공 (60+)", new Vector2(24f + (endW + endGap) * 1f, -540f), new Vector2(endW, 44f), new Color(0.46f, 0.16f, 0.22f, 1f), () => PreviewEnding(StoreEndingType.NormalEnding2_SuccessHighStress));
            CreatePanelButton(panelRootObj.transform, uiFont, "매출 실패 (총살)", new Vector2(24f + (endW + endGap) * 2f, -540f), new Vector2(endW, 44f), new Color(0.24f, 0.22f, 0.36f, 1f), () => PreviewEnding(StoreEndingType.BadEnding1_TargetShortfall));
            CreatePanelButton(panelRootObj.transform, uiFont, "알바 폭주 (폭탄)", new Vector2(24f + (endW + endGap) * 3f, -540f), new Vector2(endW, 44f), new Color(0.72f, 0.16f, 0.16f, 1f), () => PreviewEnding(StoreEndingType.BadEnding2_StressOverflow));
            CreatePanelButton(panelRootObj.transform, uiFont, "방화범 (전소)", new Vector2(24f + (endW + endGap) * 4f, -540f), new Vector2(endW, 44f), new Color(0.66f, 0.24f, 0.08f, 1f), () => PreviewEnding(StoreEndingType.BadEnding3_Arsonist));

            // Bottom status strip
            statusText = CreateLabel("StatusText", panelRootObj.transform, uiFont, "", 15, new Color(0.86f, 0.92f, 0.98f, 1f), TextAnchor.MiddleLeft);
            SetAnchoredRect(statusText.rectTransform, new Vector2(24f, -596f), new Vector2(832f, 38f));

            panelRootObj.SetActive(false);
        }

        private static Font ResolveUiFont()
        {
            Text existing = FindAnyObjectByType<Text>();
            if (existing != null && existing.font != null)
            {
                return existing.font;
            }
            return Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }

        private static Text CreateLabel(string name, Transform parent, Font font, string content, int fontSize, Color color, TextAnchor align)
        {
            GameObject obj = new GameObject(name, typeof(RectTransform), typeof(Text));
            obj.transform.SetParent(parent, false);
            Text txt = obj.GetComponent<Text>();
            txt.font = font;
            txt.text = content;
            txt.fontSize = fontSize;
            txt.color = color;
            txt.alignment = align;
            txt.raycastTarget = false;
            return txt;
        }

        private static Button CreatePanelButton(
            Transform parent,
            Font font,
            string label,
            Vector2 topLeftPos,
            Vector2 size,
            Color bgColor,
            Action onClick)
        {
            GameObject btnObj = new GameObject("Btn_" + label, typeof(RectTransform), typeof(Image), typeof(Button));
            btnObj.transform.SetParent(parent, false);
            SetAnchoredRect(btnObj.GetComponent<RectTransform>(), topLeftPos, size);

            Image img = btnObj.GetComponent<Image>();
            img.color = bgColor;

            Button btn = btnObj.GetComponent<Button>();
            btn.targetGraphic = img;
            Navigation nav = btn.navigation;
            nav.mode = Navigation.Mode.None;
            btn.navigation = nav;
            if (onClick != null)
            {
                btn.onClick.AddListener(() => onClick());
            }

            Text txt = CreateLabel("Label", btnObj.transform, font, label, 16, Color.white, TextAnchor.MiddleCenter);
            Stretch(txt.rectTransform, 6f, 2f, -6f, -2f);
            return btn;
        }

        private static void SetAnchoredRect(RectTransform rt, Vector2 topLeftPos, Vector2 size)
        {
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = topLeftPos;
            rt.sizeDelta = size;
        }

        private static void Stretch(RectTransform rt, float left, float bottom, float right, float top)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(right, top);
        }
    }
}
