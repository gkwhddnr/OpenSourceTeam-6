using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using OpenSourceTeam6.Time.Core;
using OpenSourceTeam6.Time.Unity;
using OpenSourceTeam6.UI.Core;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace OpenSourceTeam6.UI.Unity
{
    using Camera = UnityEngine.Camera;
    using Time = UnityEngine.Time;
    public sealed class StoreUiSessionController : MonoBehaviour, IUISystemPresenter
    {
        [Header("Panels")]
        [SerializeField] private LobbyPanelPresenter lobbyPanel;
        [SerializeField] private PersonaSetupPanelPresenter personaSetupPanel;
        [SerializeField] private InGameHudPresenter inGameHud;
        [SerializeField] private CommandOverlayPresenter commandOverlay;
        [SerializeField] private SettlementPanelPresenter settlementPanel;
        [SerializeField] private EmployeeSettlementPanelPresenter employeeSettlementPanel;
        [SerializeField] private EndingPanelPresenter endingPanel;
        [SerializeField] private PausePanelPresenter pausePanel;
        [SerializeField] private SettingsPanelPresenter settingsPanel;

        [Header("Optional World-Space NPC Status UI (UI-09)")]
        [SerializeField] private EmployeeWorldStatusPresenter worldStatusPresenter;
        [SerializeField] private GameObject defaultWorldStatusPrefab;

        [Header("Audio System (SND-00 ~ SND-03)")]
        [SerializeField] private StoreAudioManager audioManager;

        [Header("Cursor Lock Gate (External Adapter or Standalone Fallback)")]
        [SerializeField] private MonoBehaviour externalCursorLockGateComponent;
        [SerializeField] private StandaloneCursorLockGate standaloneFallbackGate;

        [Header("Time & Day-Night Environment (TIME-01 연동)")]
        [SerializeField] private BusinessTimeController businessTimeController;
        [SerializeField] private TimeEnvironmentController timeEnvironmentController;
        [Tooltip("추후 2일차 또는 3일차 날씨 이벤트(비) 자동 적용 여부. 1일차는 항상 맑은 낮과 밤으로 진행됩니다.")]
        [SerializeField] private bool enableDay2Or3RainEvent = false;
        [Tooltip("메인 로비 화면에서 24시간(아침→낮→노을→밤→아침)이 한 바퀴 흐르는 실제 초 단위 길이입니다.")]
        [SerializeField, Min(10f)] private float lobbyDayCycleSeconds = 120f;

        [Header("Inventory & POS Sales Ledger (물품 재고·판매·총매출)")]
        [SerializeField] private StoreInventoryManager inventoryManager;
        [SerializeField, Min(1)] private int maxPlayableDays = DailyEventRules.MaxCampaignDays;

        [Header("Settlement & Day Settings (통합 보유 재화 · 120초 규격)")]
        [SerializeField] private DaySettlementSettings settlementSettings = DaySettlementSettings.CreateUnifiedCumulativePreset();
        [SerializeField] private bool useActualItemSalesOnly = true;
        [SerializeField] private int[] dailyTargetBalancesWon =
            (int[])DaySettlementSettings.DefaultCumulativeTargetBalancesWon.Clone();

        [Header("Screen Transition Fade (화면 전환 · 일차 타이틀 페이드 연출)")]
        [SerializeField, Min(0f)] private float transitionFadeOutSeconds = 0.45f;
        [SerializeField, Min(0f)] private float transitionFadeHoldSeconds = 0.12f;
        [SerializeField, Min(0f)] private float transitionFadeInSeconds = 0.55f;
        [SerializeField, Min(0f)] private float settlementFadeOutSeconds = 0.55f;
        [SerializeField, Min(0f)] private float settlementFadeHoldSeconds = 0.14f;
        [SerializeField, Min(0f)] private float settlementFadeInSeconds = 0.55f;
        [SerializeField, Min(0f)] private float endingFadeOutSeconds = 0.35f;
        [SerializeField, Min(0f)] private float endingFadeHoldSeconds = 0.14f;
        [SerializeField, Min(0f)] private float endingFadeInSeconds = 1.05f;
        [SerializeField, Min(0f)] private float dayTitleFadeInSeconds = 0.55f;
        [SerializeField, Min(0f)] private float dayTitleHoldSeconds = 1.05f;
        [SerializeField, Min(0f)] private float dayTitleFadeOutSeconds = 0.50f;
        [SerializeField, Min(0f)] private float dayBgmStartDelaySeconds = 0.85f;
        [SerializeField, Min(0f)] private float dayBgmCrescendoSeconds = 3.0f;

        private DaySettlementSession settlementSession;
        private ICursorLockGate activeLockGate;
        private IStoreAudioPlayer activeAudioPlayer;
        private IDisposable screenLockToken;
        private IDisposable overlayLockToken;
        private IDisposable pauseLockToken;
        private IDisposable settingsLockToken;
        private IDisposable transitionLockToken;
        private string pendingScreenLockReason;
        private int externalModalCount;
        private int externalModalClosedFrame = -1;
        private int pauseOpenedFrame = -1;
        private CanvasGroup transitionFadeOverlay;
        private CanvasGroup transitionDayTitleGroup;
        private Text transitionDayTitleText;
        private GameObject cameraBlackoutQuad;
        private Material cameraBlackoutMaterial;
        private Coroutine activeFadeCoroutine;
        private bool isTransitionFading;
        private bool isDayBannerAudioHold;
        private bool isWaitingSettlementReceiptPrint;
        private FirstLaunchOnboardingController onboardingController;
        private IPersonaConfirmEvaluator personaConfirmEvaluator;
        private StoreEndingCinematicDirector endingCinematicDirector;
        private bool stressOverflowEndingTriggered;
        private bool isSettlementFadePending;
        private bool isEndingFadePending;
        private string lastEmployeeAiDialogue;

        private float remainingDaySeconds;
        private float totalDaySeconds;
        private float lobbyAmbientElapsedSeconds;
        private bool ownsFallbackExternalClock;
        private int fallbackActiveTimeDayId;
        private EmployeeHudSnapshot lastEmployeeSnapshot;
        private DaySettlementResult lastSettlementResult;
        private VoiceProcessStage lastVoiceStage = VoiceProcessStage.Idle;
        private bool isCrisisBgmLatched;
        private readonly Dictionary<int, StoreReputationDaySnapshot> reputationSnapshotsByDay = new Dictionary<int, StoreReputationDaySnapshot>();
        private StoreReputationDaySnapshot latestReputationSnapshot = StoreReputationDaySnapshot.CreateDefault();
        private readonly Dictionary<int, float> dailyClosingStressByDay = new Dictionary<int, float>();
        private readonly Dictionary<int, DayStartCheckpoint> dayStartCheckpoints = new Dictionary<int, DayStartCheckpoint>();
        private int gameOverDay;

        private readonly struct DayStartCheckpoint
        {
            public readonly int BalanceWon;
            public readonly float DurationSeconds;
            public readonly EmployeePersonaSetupData Persona;
            public readonly EmployeeHudSnapshot Employee;
            public readonly StoreInventoryManager.DayStartCheckpoint Inventory;

            public DayStartCheckpoint(
                int balanceWon, float durationSeconds, EmployeePersonaSetupData persona,
                EmployeeHudSnapshot employee, StoreInventoryManager.DayStartCheckpoint inventory)
            {
                BalanceWon = balanceWon;
                DurationSeconds = durationSeconds;
                Persona = persona;
                Employee = employee;
                Inventory = inventory;
            }
        }

        public UiScreenMode CurrentMode { get; private set; } = UiScreenMode.Lobby;
        public EmployeePersonaSetupData CurrentPersona { get; private set; } = EmployeePersonaPresets.CreatePreset1();
        public IStoreAudioPlayer AudioPlayer => activeAudioPlayer;
        public bool IsPersonaSetupOpen => personaSetupPanel != null && personaSetupPanel.IsVisible;
        public bool IsCommandOverlayOpen => commandOverlay != null && commandOverlay.IsOpen;
        public bool IsPauseMenuOpen => pausePanel != null && pausePanel.IsOpen;
        public bool IsSettingsOpen => settingsPanel != null && settingsPanel.IsOpen;
        public bool IsSettlementVisible => (settlementPanel != null && settlementPanel.IsVisible) ||
                                           (employeeSettlementPanel != null && employeeSettlementPanel.IsVisible);
        public bool IsEmployeeSettlementVisible => employeeSettlementPanel != null && employeeSettlementPanel.IsVisible;
        public bool IsEndingCinematicPlaying => endingCinematicDirector != null && endingCinematicDirector.IsPlaying;
        public bool IsEndingVisible => (endingPanel != null && endingPanel.IsVisible) || IsEndingCinematicPlaying;
        public bool IsTransitionFading => isTransitionFading;
        public bool IsOnboardingBlocking => onboardingController != null && onboardingController.IsBlockingInput;
        public bool IsExternalModalOpen => externalModalCount > 0;
        public bool IsReplayingDay { get; private set; }
        public float CurrentEmployeeStress => lastEmployeeSnapshot.Stress;
        public float CurrentEmployeeFatigue => lastEmployeeSnapshot.Fatigue;
        public float CurrentEmployeeLoyalty => lastEmployeeSnapshot.Loyalty;
        public StaffWorkRole CurrentEmployeeRole => lastEmployeeSnapshot.CurrentRole;
        public StaffMoveBadge CurrentEmployeeMoveBadge => lastEmployeeSnapshot.MoveBadge;
        public float CurrentMouseSensitivityMultiplier => settingsPanel != null
            ? settingsPanel.MouseSensitivityMultiplier
            : Mathf.Clamp(
                PlayerPrefs.GetFloat(SettingsPanelPresenter.MouseSensitivityPrefKey, 1.0f),
                SettingsPanelPresenter.MinMouseSensitivity,
                SettingsPanelPresenter.MaxMouseSensitivity);
        public int CurrentDayNumber => settlementSession != null ? settlementSession.DayNumber : 1;
        public float RemainingDaySeconds => remainingDaySeconds;
        public float TotalDaySeconds => totalDaySeconds;
        public float DayProgress => StoreDayTimeRules.ComputeDayProgress(remainingDaySeconds, totalDaySeconds);
        public float CurrentGameHour => businessTimeController != null
            ? businessTimeController.GameHour
            : StoreDayTimeRules.ComputeGameHour(DayProgress);
        public StoreTimeOfDayPhase CurrentTimeOfDayPhase => StoreDayTimeRules.ClassifyPhase(CurrentGameHour);
        public bool IsNightTime => StoreDayTimeRules.IsNightTime(CurrentGameHour);
        public bool IsRainWeather => timeEnvironmentController != null && timeEnvironmentController.IsRain;
        public StoreReputationDaySnapshot LatestStoreReputationSnapshot => latestReputationSnapshot;

        public void ClearStoreReputationHistory()
        {
            reputationSnapshotsByDay.Clear();
            latestReputationSnapshot = StoreReputationDaySnapshot.CreateDefault();
        }

        public void UpdateStoreReputationSnapshot(int forDayNumber, StoreReputationDaySnapshot snapshot)
        {
            int clampedDay = Mathf.Clamp(forDayNumber, 1, DailyEventRules.MaxCampaignDays + 1);
            reputationSnapshotsByDay[clampedDay] = snapshot;
            latestReputationSnapshot = snapshot;
        }

        public bool TryGetStoreReputationSnapshotForDay(int dayNumber, out StoreReputationDaySnapshot snapshot)
        {
            int clampedDay = DailyEventRules.ClampDay(dayNumber);
            return reputationSnapshotsByDay.TryGetValue(clampedDay, out snapshot);
        }

        public void ClearCampaignStressHistory()
        {
            dailyClosingStressByDay.Clear();
        }

        public bool TryGetAverageClosingStress(out float averageStress, out int recordedDayCount)
        {
            recordedDayCount = 0;
            foreach (KeyValuePair<int, float> entry in dailyClosingStressByDay)
            {
                if (entry.Key >= 1)
                {
                    recordedDayCount++;
                }
            }

            if (recordedDayCount <= 0)
            {
                averageStress = StressRules.ClampStat(lastEmployeeSnapshot.Stress);
                return false;
            }

            averageStress = StoreEndingRules.ComputeAverageClosingStress(
                dailyClosingStressByDay,
                lastEmployeeSnapshot.Stress);
            return true;
        }

        public event Action<EmployeePersonaSetupData> PersonaConfirmed;
        public event Action<string> TextCommandSubmitted;
        public event Action CancelWorkRequested;
        public event Action VoiceRecordToggleRequested;
        public event Action DayStarted;
        public event Action<StringBuilder> AppendDaySettlementDetails;
        public event Action<string, float> EventReputationPenaltyRecorded;
        public event Action<float> MouseSensitivityChanged;
        public event Action<StaffWorkRole> EmployeeTaskCompleted;

        private void Awake()
        {
            SanitizeLegacySerializedEconomySettings();
            settlementSession = new DaySettlementSession(settlementSettings);
            settlementSession.SetUseActualItemSalesOnly(useActualItemSalesOnly);
            settlementSession.SetTargetBalanceWon(ComputeTargetBalanceForDay(1));
            settlementSession.SetTargetSalesRevenueWon(0);
            settlementSession.SetFixedOperatingCostWon(0);
            ResolveCursorLockGate();
            ResolveAudioPlayer();
            ResolveTimeSystem();
            CurrentPersona = EmployeePersonaPresets.CreatePreset1();
            EmotionStatRates demoRates = EmotionStatRates.CreateDemoDefault();
            lastEmployeeSnapshot = new EmployeeHudSnapshot(
                CurrentPersona.EmployeeName,
                CurrentPersona.PersonalityTraits,
                StaffWorkRole.Idle,
                "IDLE",
                StaffMoveBadge.Idle,
                demoRates.InitialStress,
                demoRates.InitialFatigue,
                CurrentPersona.Profile.Loyalty);
            SetWorldStatusPresenter(worldStatusPresenter);
        }

        private void SanitizeLegacySerializedEconomySettings()
        {
            // 구버전 데모 프리셋(초기 재화 50,000원·원가 30%·고정비 20,000원)이 직렬화 남아있는 프리팹/씬을
            // 통합 보유 재화 방식(0원 시작·원가 0%·고정비 0원)으로 안전하게 보정한다.
            bool isLegacyDemoPreset =
                settlementSettings.StartingBalanceWon == 50000 &&
                Mathf.Abs(settlementSettings.CostOfGoodsRatio - 0.3f) < 0.001f &&
                settlementSettings.FixedOperatingCostWon == 20000;
            if (isLegacyDemoPreset)
            {
                settlementSettings.StartingBalanceWon = 0;
                settlementSettings.TargetBalanceWon = ComputeTargetBalanceForDay(1);
                settlementSettings.TargetSalesRevenueWon = 0;
                settlementSettings.CostOfGoodsRatio = 0f;
                settlementSettings.FixedOperatingCostWon = 0;
                settlementSettings.UseActualItemSalesOnly = useActualItemSalesOnly;
            }

            if (maxPlayableDays == 3)
            {
                maxPlayableDays = DailyEventRules.MaxCampaignDays;
            }
        }

        private void OnEnable()
        {
            ResolveCursorLockGate();
            ResolveAudioPlayer();
            ResolveTimeSystem();
            if (settingsPanel != null)
            {
                settingsPanel.BindAudioPlayer(activeAudioPlayer);
            }

            if (personaSetupPanel != null)
            {
                personaSetupPanel.BindAudioPlayer(activeAudioPlayer);
                if (personaConfirmEvaluator == null)
                {
                    personaConfirmEvaluator = new VoicePersonaEvaluationBridge();
                }
                personaSetupPanel.SetConfirmEvaluator(personaConfirmEvaluator);
                personaSetupPanel.ConfirmStartClicked += HandlePersonaConfirmStartClicked;
            }

            if (lobbyPanel != null)
            {
                lobbyPanel.BindAudioPlayer(activeAudioPlayer);
                lobbyPanel.StartClicked += HandleLobbyStartClicked;
                lobbyPanel.SettingsClicked += OpenSettingsPanel;
                lobbyPanel.QuitClicked += HandleLobbyQuitClicked;
            }

            if (inGameHud != null)
            {
                inGameHud.OpenCommandOverlayClicked += ToggleCommandOverlay;
                inGameHud.EmployeeCardFoldToggleClicked += ToggleEmployeeStatusCardFold;
                inGameHud.StoreMapFoldToggleClicked += ToggleStoreMapFold;
                inGameHud.ChatHistoryToggleClicked += ToggleChatHistoryDrawer;
            }

            if (commandOverlay != null)
            {
                commandOverlay.CommandSubmitted += HandleOverlayCommandSubmitted;
                commandOverlay.CancelWorkClicked += HandleOverlayCancelClicked;
                commandOverlay.CloseRequested += CloseCommandOverlay;
            }

            if (pausePanel != null)
            {
                pausePanel.ResumeClicked += ClosePauseMenu;
                pausePanel.OpenSettingsClicked += OpenSettingsPanel;
                pausePanel.ReturnLobbyClicked += ShowLobby;
            }

            if (settingsPanel != null)
            {
                settingsPanel.CloseRequested += CloseSettingsPanel;
                settingsPanel.MouseSensitivityChanged += HandleMouseSensitivityChanged;
            }

            if (settlementPanel != null)
            {
                settlementPanel.BindAudioPlayer(activeAudioPlayer);
                settlementPanel.PosPrintRequested += HandleSettlementPosPrintRequested;
                settlementPanel.NextDayClicked += HandleNextDayClicked;
                settlementPanel.ViewEndingClicked += ShowEndingScreen;
                settlementPanel.RetryDayClicked += HandleRetryDayClicked;
                settlementPanel.ReturnLobbyClicked += ShowLobby;
            }

            if (employeeSettlementPanel != null)
            {
                employeeSettlementPanel.BindAudioPlayer(activeAudioPlayer);
                employeeSettlementPanel.WageSettlementConfirmed -= HandleEmployeeWageSettlementConfirmed;
                employeeSettlementPanel.WageSettlementConfirmed += HandleEmployeeWageSettlementConfirmed;
            }

            if (endingPanel != null)
            {
                endingPanel.BindAudioPlayer(activeAudioPlayer);
                endingPanel.RetryClicked += HandleRetryDayClicked;
                endingPanel.ReturnLobbyClicked += ShowLobby;
                endingPanel.ViewCinematicRequested += HandleEndingViewCinematicRequested;
                endingPanel.PreviewEndingSelected += HandleEndingPreviewSelected;
            }

            EnsureOnboardingController().TryPlayFirstLaunchBootIntro(
                ResolveTransitionTitleFont(),
                SyncBgmForCurrentState);
            ShowLobby();
            UiCrispTypographyUtility.ApplyToHierarchy(gameObject);
        }

        private void Start()
        {
            FlushPendingScreenLock();
            if (Application.isPlaying && FindAnyObjectByType<StoreDayEventDebugController>() == null)
            {
                gameObject.AddComponent<StoreDayEventDebugController>();
            }
        }

        private void OnDisable()
        {
            if (personaSetupPanel != null)
            {
                personaSetupPanel.ConfirmStartClicked -= HandlePersonaConfirmStartClicked;
            }

            if (lobbyPanel != null)
            {
                lobbyPanel.StartClicked -= HandleLobbyStartClicked;
                lobbyPanel.SettingsClicked -= OpenSettingsPanel;
                lobbyPanel.QuitClicked -= HandleLobbyQuitClicked;
            }

            if (inGameHud != null)
            {
                inGameHud.OpenCommandOverlayClicked -= ToggleCommandOverlay;
                inGameHud.EmployeeCardFoldToggleClicked -= ToggleEmployeeStatusCardFold;
                inGameHud.StoreMapFoldToggleClicked -= ToggleStoreMapFold;
                inGameHud.ChatHistoryToggleClicked -= ToggleChatHistoryDrawer;
            }

            if (commandOverlay != null)
            {
                commandOverlay.CommandSubmitted -= HandleOverlayCommandSubmitted;
                commandOverlay.CancelWorkClicked -= HandleOverlayCancelClicked;
                commandOverlay.CloseRequested -= CloseCommandOverlay;
            }

            if (pausePanel != null)
            {
                pausePanel.ResumeClicked -= ClosePauseMenu;
                pausePanel.OpenSettingsClicked -= OpenSettingsPanel;
                pausePanel.ReturnLobbyClicked -= ShowLobby;
            }

            if (settingsPanel != null)
            {
                settingsPanel.CloseRequested -= CloseSettingsPanel;
                settingsPanel.MouseSensitivityChanged -= HandleMouseSensitivityChanged;
            }

            if (settlementPanel != null)
            {
                settlementPanel.PosPrintRequested -= HandleSettlementPosPrintRequested;
                settlementPanel.NextDayClicked -= HandleNextDayClicked;
                settlementPanel.ViewEndingClicked -= ShowEndingScreen;
                settlementPanel.RetryDayClicked -= HandleRetryDayClicked;
                settlementPanel.ReturnLobbyClicked -= ShowLobby;
            }
            isWaitingSettlementReceiptPrint = false;

            if (employeeSettlementPanel != null)
            {
                employeeSettlementPanel.WageSettlementConfirmed -= HandleEmployeeWageSettlementConfirmed;
            }

            if (endingPanel != null)
            {
                endingPanel.RetryClicked -= HandleRetryDayClicked;
                endingPanel.ReturnLobbyClicked -= ShowLobby;
                endingPanel.ViewCinematicRequested -= HandleEndingViewCinematicRequested;
                endingPanel.PreviewEndingSelected -= HandleEndingPreviewSelected;
            }
            StopEndingCinematic();

            if (businessTimeController != null)
            {
                businessTimeController.ClearAmbientPreview();
                businessTimeController.Clock.IsPaused = false;
                if (ownsFallbackExternalClock)
                {
                    businessTimeController.ReleaseExternalClock();
                }
            }
            ownsFallbackExternalClock = false;
            fallbackActiveTimeDayId = 0;

            CancelActiveFadeTransition();
            RestoreTimeScale();
            ReleaseTransitionLock();
            ReleaseSettingsLock();
            ReleasePauseLock();
            ReleaseOverlayLock();
            ReleaseScreenLock();
        }

        private void Update()
        {
            FlushPendingScreenLock();
            SyncRainAmbienceAudio();
            TickLobbyAmbientTime();
            if (!IsPersonaSetupOpen && !IsCommandOverlayOpen)
            {
                KoreanImeInputFieldHelper.SetImeCompositionMode(IMECompositionMode.Off);
            }
            if (isTransitionFading || IsOnboardingBlocking || StoreStartupLoadingWarmup.IsWarmingUp) return;

            bool externalModalBlocking = IsExternalModalOpen || externalModalClosedFrame == Time.frameCount;
            if (!externalModalBlocking)
            {
                HandleGlobalEscapeHotkey();
            }

            if (CurrentMode != UiScreenMode.InGame || IsPauseMenuOpen || IsSettingsOpen) return;

            if (!externalModalBlocking)
            {
                HandleInGameHotkeys();
            }

            if (remainingDaySeconds > 0f)
            {
                remainingDaySeconds = Mathf.Max(0f, remainingDaySeconds - Time.deltaTime);
                if (ownsFallbackExternalClock && businessTimeController != null && fallbackActiveTimeDayId > 0)
                {
                    businessTimeController.ApplyExternalProgress(fallbackActiveTimeDayId, DayProgress);
                }
                RefreshTopBar();

                if (remainingDaySeconds <= 0f)
                {
                    CompleteDayAndShowSettlement(lastEmployeeSnapshot.Stress);
                }
            }
        }

        private void LateUpdate()
        {
            if (CurrentMode == UiScreenMode.InGame && !IsPauseMenuOpen && !IsSettingsOpen && businessTimeController != null)
            {
                RefreshTopBar();
            }

            float transitionAlpha = isTransitionFading && transitionFadeOverlay != null
                ? transitionFadeOverlay.alpha
                : 0f;
            float bootAlpha = onboardingController != null
                ? onboardingController.BootIntroBackdropAlpha
                : 0f;
            UpdateCameraBlackoutCurtain(Mathf.Max(transitionAlpha, bootAlpha));
        }

        private void OnDestroy()
        {
            StopEndingCinematic();
            DestroyCameraBlackoutCurtain();
        }

        public void BindTimeSystem(BusinessTimeController timeController, TimeEnvironmentController environmentController = null)
        {
            businessTimeController = timeController;
            if (environmentController != null)
            {
                timeEnvironmentController = environmentController;
            }
            else if (businessTimeController != null && timeEnvironmentController == null)
            {
                timeEnvironmentController = businessTimeController.GetComponent<TimeEnvironmentController>();
            }

            SyncTimeSystemPauseState();
            RefreshTopBar();
        }

        private void SyncRainAmbienceAudio()
        {
            if (audioManager == null) return;

            bool shouldRainSound =
                CurrentMode == UiScreenMode.InGame &&
                !isTransitionFading &&
                !StoreStartupLoadingWarmup.IsWarmingUp &&
                IsRainWeather;
            bool pauseRain = shouldRainSound && (IsPauseMenuOpen || IsSettingsOpen);

            audioManager.SetRainAmbienceTarget(
                shouldRainSound,
                fadeInSeconds: 2.8f,
                fadeOutSeconds: 2.8f,
                maxVolumeScale: 0.72f);
            audioManager.SetRainAmbiencePaused(pauseRain);
        }

        public void SetRainWeather(bool isRain)
        {
            ResolveTimeSystem();
            if (timeEnvironmentController != null)
            {
                timeEnvironmentController.IsRain = isRain;
            }
        }

        public void AdvanceRemainingDaySeconds(float secondsToSkip)
        {
            if (CurrentMode != UiScreenMode.InGame || remainingDaySeconds <= 0f) return;
            if (float.IsNaN(secondsToSkip) || float.IsInfinity(secondsToSkip) || secondsToSkip <= 0f) return;

            remainingDaySeconds = Mathf.Max(0.1f, remainingDaySeconds - secondsToSkip);
            if (ownsFallbackExternalClock && businessTimeController != null && fallbackActiveTimeDayId > 0)
            {
                businessTimeController.ApplyExternalProgress(fallbackActiveTimeDayId, DayProgress);
            }
            RefreshTopBar();
        }

        public void SetWorldStatusPresenter(EmployeeWorldStatusPresenter presenter)
        {
            worldStatusPresenter = presenter;
            if (worldStatusPresenter != null)
            {
                if (inGameHud != null) worldStatusPresenter.BindHud(inGameHud.OverlayRoot);
                worldStatusPresenter.RenderSnapshot(lastEmployeeSnapshot);
            }
        }

        public void BindEmployeeTarget(Transform employeeTransform, Transform cameraTransform = null)
        {
            if (employeeTransform == null) return;

            if (worldStatusPresenter == null)
            {
                worldStatusPresenter = employeeTransform.GetComponentInChildren<EmployeeWorldStatusPresenter>(true);
            }

            if (worldStatusPresenter == null && defaultWorldStatusPrefab != null)
            {
                GameObject instance = Instantiate(defaultWorldStatusPrefab);
                instance.name = "EmployeeWorldStatusUI";
                worldStatusPresenter = instance.GetComponent<EmployeeWorldStatusPresenter>();
            }

            if (worldStatusPresenter != null)
            {
                worldStatusPresenter.SetFollowTarget(employeeTransform);
                SetWorldStatusPresenter(worldStatusPresenter);
            }
        }

        public void SetAudioPlayer(IStoreAudioPlayer player)
        {
            activeAudioPlayer = player;
            if (lobbyPanel != null)
            {
                lobbyPanel.BindAudioPlayer(activeAudioPlayer);
            }

            if (settingsPanel != null)
            {
                settingsPanel.BindAudioPlayer(activeAudioPlayer);
            }

            if (personaSetupPanel != null)
            {
                personaSetupPanel.BindAudioPlayer(activeAudioPlayer);
            }

            if (endingPanel != null)
            {
                endingPanel.BindAudioPlayer(activeAudioPlayer);
            }

            SyncBgmForCurrentState();
        }

        public void PlaySfx(StoreSfxId sfxId, float volumeScale = 1f)
        {
            activeAudioPlayer?.PlaySfx(sfxId, volumeScale);
        }

        public IDisposable AcquireExternalModalLock(string reason)
        {
            ResolveCursorLockGate();
            externalModalCount++;
            IDisposable innerLock = null;
            if (activeLockGate != null)
            {
                try
                {
                    innerLock = activeLockGate.AcquireLock(string.IsNullOrWhiteSpace(reason) ? "ExternalModal" : reason);
                }
                catch (Exception)
                {
                    innerLock = null;
                }
            }

            return new ExternalModalLease(this, innerLock);
        }

        private void ReleaseExternalModalLease(IDisposable innerLock)
        {
            externalModalCount = Mathf.Max(0, externalModalCount - 1);
            externalModalClosedFrame = Time.frameCount;
            innerLock?.Dispose();
        }

        private sealed class ExternalModalLease : IDisposable
        {
            private StoreUiSessionController owner;
            private IDisposable innerLock;

            public ExternalModalLease(StoreUiSessionController owner, IDisposable innerLock)
            {
                this.owner = owner;
                this.innerLock = innerLock;
            }

            public void Dispose()
            {
                if (owner == null) return;
                StoreUiSessionController target = owner;
                IDisposable lockToRelease = innerLock;
                owner = null;
                innerLock = null;
                target.ReleaseExternalModalLease(lockToRelease);
            }
        }

        private void HandleMouseSensitivityChanged(float multiplier)
        {
            MouseSensitivityChanged?.Invoke(multiplier);
        }

        public void SetExternalCursorLockGate(ICursorLockGate externalGate)
        {
            ReleaseTransitionLock();
            ReleaseSettingsLock();
            ReleasePauseLock();
            ReleaseOverlayLock();
            ReleaseScreenLock();
            activeLockGate = externalGate;

            if (standaloneFallbackGate != null && externalGate != null && !ReferenceEquals(externalGate, standaloneFallbackGate))
            {
                standaloneFallbackGate.SetApplyUnityCursorState(false);
            }

            ReapplyCurrentLocks();
        }

        public void ShowLobby()
        {
            CancelActiveFadeTransition();
            stressOverflowEndingTriggered = false;
            gameOverDay = 0;
            dayStartCheckpoints.Clear();
            ClearCampaignStressHistory();
            lastEmployeeAiDialogue = string.Empty;
            CloseSettingsPanel();
            ClosePauseMenu();
            CloseCommandOverlay();
            RestoreTimeScale();

            CurrentMode = UiScreenMode.Lobby;
            StopEndingCinematic();
            isWaitingSettlementReceiptPrint = false;
            remainingDaySeconds = totalDaySeconds > 0f ? totalDaySeconds : settlementSettings.DayDurationSeconds;
            ResetTimeSystemForDayEnd(resetLobbyClockToMorning: true);
            SyncTimeSystemPauseState();

            if (lobbyPanel != null) lobbyPanel.SetVisible(true);
            if (personaSetupPanel != null) personaSetupPanel.SetVisible(false);
            if (inGameHud != null) inGameHud.SetVisible(false);
            if (settlementPanel != null) settlementPanel.SetVisible(false);
            if (employeeSettlementPanel != null) employeeSettlementPanel.SetVisible(false);
            if (endingPanel != null) endingPanel.SetVisible(false);
            onboardingController?.HideResumeGuideWithoutSaving();

            SyncBgmForCurrentState();
            AcquireScreenLock("LobbyScreen");
        }

        public void ShowPersonaSetup()
        {
            if (personaSetupPanel == null)
            {
                StartDay(1, settlementSettings.StartingBalanceWon, settlementSettings.DayDurationSeconds);
                return;
            }

            CancelActiveFadeTransition();
            stressOverflowEndingTriggered = false;
            CloseSettingsPanel();
            ClosePauseMenu();
            CloseCommandOverlay();
            RestoreTimeScale();

            CurrentMode = UiScreenMode.Lobby;
            StopEndingCinematic();
            isWaitingSettlementReceiptPrint = false;

            if (lobbyPanel != null) lobbyPanel.SetVisible(false);
            if (inGameHud != null) inGameHud.SetVisible(false);
            if (settlementPanel != null) settlementPanel.SetVisible(false);
            if (employeeSettlementPanel != null) employeeSettlementPanel.SetVisible(false);
            if (endingPanel != null) endingPanel.SetVisible(false);
            KoreanImeInputFieldHelper.ClearAndDisableIme();
            personaSetupPanel.SetVisible(true);
            EnsureOnboardingController().TryShowFirstPlayResumeGuide(ResolveTransitionTitleFont(), activeAudioPlayer);

            SyncBgmForCurrentState();
            AcquireScreenLock("PersonaSetupScreen");
        }

        public void StartDay(int dayNumber, int startingBalanceWon, float durationSeconds)
        {
            StartDayInternal(dayNumber, startingBalanceWon, durationSeconds, playDoorChime: true);
        }

        private void StartDayInternal(
            int dayNumber, int startingBalanceWon, float durationSeconds, bool playDoorChime,
            StoreInventoryManager.DayStartCheckpoint inventoryCheckpoint = null)
        {
            dayNumber = Mathf.Max(1, dayNumber);
            gameOverDay = 0;
            if (settlementSession == null)
            {
                settlementSession = new DaySettlementSession(settlementSettings);
            }
            settlementSession.SetUseActualItemSalesOnly(useActualItemSalesOnly);

            if (inventoryManager == null)
            {
                inventoryManager = FindAnyObjectByType<StoreInventoryManager>();
                if (inventoryManager == null && Application.isPlaying)
                {
                    GameObject invObj = new GameObject("Store_InventoryManager");
                    inventoryManager = invObj.AddComponent<StoreInventoryManager>();
                }
            }

            settlementSession.SetTargetBalanceWon(ComputeTargetBalanceForDay(dayNumber));
            settlementSession.SetTargetSalesRevenueWon(0);
            settlementSession.SetFixedOperatingCostWon(0);
            settlementSession.Reset(dayNumber, startingBalanceWon);

            if (dayNumber == 1)
            {
                dayStartCheckpoints.Clear();
                ClearStoreReputationHistory();
                ClearCampaignStressHistory();
            }

            if (dayNumber == 1 || IsReplayingDay)
            {
                lastEmployeeAiDialogue = string.Empty;
                inGameHud?.ClearChatLog();
                inGameHud?.SetChatHistoryExpanded(false);
            }

            if (inventoryManager != null)
            {
                if (inventoryCheckpoint != null)
                    inventoryManager.RestoreDayStartCheckpoint(inventoryCheckpoint, dayNumber);
                else if (dayNumber == 1)
                    inventoryManager.ResetForNewGame();
                else
                    inventoryManager.BeginNextDay(dayNumber);
            }

            remainingDaySeconds = durationSeconds > 0f ? durationSeconds : settlementSettings.DayDurationSeconds;
            totalDaySeconds = remainingDaySeconds;

            CloseSettingsPanel();
            ClosePauseMenu();
            CloseCommandOverlay();
            ReleaseScreenLock();
            RestoreTimeScale();

            stressOverflowEndingTriggered = false;
            CurrentMode = UiScreenMode.InGame;
            StopEndingCinematic();
            lastVoiceStage = VoiceProcessStage.Idle;
            isCrisisBgmLatched = false;
            isWaitingSettlementReceiptPrint = false;
            if (lobbyPanel != null) lobbyPanel.SetVisible(false);
            if (personaSetupPanel != null) personaSetupPanel.SetVisible(false);
            if (settlementPanel != null) settlementPanel.SetVisible(false);
            if (employeeSettlementPanel != null) employeeSettlementPanel.SetVisible(false);
            if (endingPanel != null) endingPanel.SetVisible(false);
            if (inGameHud != null)
            {
                inGameHud.SetVisible(true);
                inGameHud.SetEmployeeCardCollapsed(false);
                inGameHud.SetStoreMapCollapsed(true);
                inGameHud.RenderEmployee(lastEmployeeSnapshot);
                inGameHud.RenderVoiceStage(VoiceProcessStage.Idle, string.Empty);
                inGameHud.RenderFeedback(new VoiceCommandFeedback(
                    CommandFeedbackKind.Info,
                    string.Empty,
                    string.Empty,
                    "[V] 음성 지시  ·  [Tab] 텍스트 명령  ·  [H] 대화 기록"));
            }

            if (worldStatusPresenter != null)
            {
                worldStatusPresenter.RenderSnapshot(lastEmployeeSnapshot);
                worldStatusPresenter.ShowSpeechBubble(string.Empty, CommandFeedbackKind.Info);
            }

            PrepareTimeSystemForDayStart(dayNumber);
            DayStarted?.Invoke();
            StoreInventoryManager.DayStartCheckpoint openingInventory = inventoryManager != null
                ? inventoryManager.CaptureDayStartCheckpoint()
                : null;
            dayStartCheckpoints[dayNumber] = new DayStartCheckpoint(
                startingBalanceWon, totalDaySeconds, CurrentPersona, lastEmployeeSnapshot, openingInventory);
            RefreshTopBar();
            if (playDoorChime)
            {
                activeAudioPlayer?.PlaySfx(StoreSfxId.StoreDoorChime);
            }
            SyncBgmForCurrentState();
        }

        public void UpdateEmployeeHud(EmployeeHudSnapshot snapshot)
        {
            StaffMoveBadge previousBadge = lastEmployeeSnapshot.MoveBadge;
            float previousStress = lastEmployeeSnapshot.Stress;
            lastEmployeeSnapshot = snapshot;
            if (Mathf.Abs(snapshot.Stress - previousStress) >= 1f)
            {
                Debug.Log($"[StoreUI] 직원 상태 갱신: 스트레스 {previousStress:F0} -> {snapshot.Stress:F0}, 피로 {snapshot.Fatigue:F0}, 역할={snapshot.CurrentRole}, 행동={snapshot.ActionCodeLabel}");
            }

            if (inGameHud != null)
            {
                inGameHud.RenderEmployee(snapshot);
            }

            if (worldStatusPresenter != null)
            {
                worldStatusPresenter.RenderSnapshot(snapshot);
            }

            if (CurrentMode == UiScreenMode.InGame)
            {
                if (previousBadge != StaffMoveBadge.Arrived &&
                    snapshot.MoveBadge == StaffMoveBadge.Arrived &&
                    snapshot.CurrentRole != StaffWorkRole.Idle)
                {
                    activeAudioPlayer?.PlaySfx(StoreSfxId.WorkTaskComplete);
                }

                if (!IsEndingVisible &&
                    !isTransitionFading &&
                    !stressOverflowEndingTriggered &&
                    snapshot.Stress >= StoreEndingRules.StressOverflowThreshold)
                {
                    stressOverflowEndingTriggered = true;
                    CompleteDayAndShowSettlement(snapshot.Stress);
                    return;
                }

                SyncBgmForCurrentState();
            }
        }

        public void PushVoiceStage(VoiceProcessStage stage, string recognizedTranscript)
        {
            if (StoreAudioRules.TryResolveVoiceStageSfx(lastVoiceStage, stage, out StoreSfxId sfxId))
            {
                activeAudioPlayer?.PlaySfx(sfxId);
            }

            lastVoiceStage = stage;

            if (inGameHud != null)
            {
                inGameHud.RenderVoiceStage(stage, recognizedTranscript);
            }

            if (stage == VoiceProcessStage.Processing && !string.IsNullOrWhiteSpace(recognizedTranscript))
            {
                inGameHud?.AppendChatLog("사장", recognizedTranscript, ChatLogSenderKind.Player);
            }
        }

        public void AppendCustomerChatLog(string speakerLabel, string message)
        {
            if (string.IsNullOrWhiteSpace(message)) return;
            string speaker = string.IsNullOrWhiteSpace(speakerLabel) ? "손님" : speakerLabel;
            inGameHud?.AppendChatLog(speaker, message, ChatLogSenderKind.Customer);
        }

        public void PushCommandFeedback(VoiceCommandFeedback feedback)
        {
            PushCommandFeedback(feedback, playFeedbackSfx: true);
        }

        public void PushCommandFeedback(VoiceCommandFeedback feedback, bool playFeedbackSfx)
        {
            if (playFeedbackSfx && StoreAudioRules.TryResolveFeedbackSfx(feedback.Kind, out StoreSfxId sfxId))
            {
                activeAudioPlayer?.PlaySfx(sfxId);
            }

            // 게임 소리와 현장 관찰로 이벤트를 공략할 수 있도록 이벤트 발생·진행·감점 로그는
            // 하단 안내 바와 대화 기록(H) 모두에 띄우지 않는다. (효과음·손님 대사·알바 대사·오류는 유지)
            bool suppressEventUi = string.IsNullOrWhiteSpace(feedback.EmployeeDialogue) &&
                                   IsSuppressedStoreEventFeedback(feedback);
            if (suppressEventUi)
            {
                return;
            }

            if (inGameHud != null)
            {
                inGameHud.RenderFeedback(feedback);
            }

            if (!string.IsNullOrWhiteSpace(feedback.EmployeeDialogue))
            {
                lastEmployeeAiDialogue = feedback.EmployeeDialogue.Trim();
                inGameHud?.AppendChatLog(CurrentPersona.EmployeeName, feedback.EmployeeDialogue, ChatLogSenderKind.Employee);
            }
            else if (ShouldAppendFeedbackToChatLog(feedback, out string logSpeaker, out ChatLogSenderKind logKind))
            {
                inGameHud?.AppendChatLog(logSpeaker, feedback.DetailMessage, logKind);
            }

            if (worldStatusPresenter != null && !string.IsNullOrWhiteSpace(feedback.EmployeeDialogue))
            {
                worldStatusPresenter.ShowSpeechBubble(feedback.EmployeeDialogue, feedback.Kind);
            }
        }

        private static bool IsSuppressedStoreEventFeedback(VoiceCommandFeedback feedback)
        {
            string code = feedback.ActionSummary ?? string.Empty;
            if (string.IsNullOrEmpty(code))
            {
                return false;
            }

            // 담배 오선택(CIG_WRONG)은 플레이어가 직접 틀린 담배를 집었을 때의 입력 오류이므로 유지
            if (code == "CIG_WRONG")
            {
                return false;
            }

            return code.StartsWith("ARSONIST_", StringComparison.Ordinal) ||
                   code.StartsWith("AUDITOR_", StringComparison.Ordinal) ||
                   code.StartsWith("CIGARETTE_", StringComparison.Ordinal) ||
                   code.StartsWith("CIG_", StringComparison.Ordinal) ||
                   code.StartsWith("DINING_", StringComparison.Ordinal) ||
                   code.StartsWith("DRAIN_", StringComparison.Ordinal) ||
                   code.StartsWith("FLOOD_", StringComparison.Ordinal) ||
                   code.StartsWith("MESSY_SHELF", StringComparison.Ordinal) ||
                   code.StartsWith("POLICE_", StringComparison.Ordinal) ||
                   code.StartsWith("RAIN_", StringComparison.Ordinal) ||
                   code.StartsWith("SHOPLIFTER_", StringComparison.Ordinal) ||
                   code.StartsWith("SPILL_", StringComparison.Ordinal) ||
                   code.StartsWith("TRASH_", StringComparison.Ordinal) ||
                   code.StartsWith("TROUBLEMAKER_", StringComparison.Ordinal) ||
                   code.StartsWith("CLEAN_", StringComparison.Ordinal) ||
                   code.StartsWith("POS_CHECKOUT", StringComparison.Ordinal) ||
                   code == "PHONE_IDLE" ||
                   code == "CHECKOUT_TIMEOUT_WALKOUT" ||
                   code == "OUT_OF_STOCK_WALKOUT";
        }

        /// <summary>
        /// 하단 대화 로그(H)를 깔끔하게 유지하기 위해 나·알바·손님 대사 외에는
        /// 실제 음성/명령/시스템 오류 메시지만 선별 기록한다.
        /// </summary>
        private static bool ShouldAppendFeedbackToChatLog(
            VoiceCommandFeedback feedback,
            out string speakerLabel,
            out ChatLogSenderKind senderKind)
        {
            speakerLabel = "오류";
            senderKind = ChatLogSenderKind.Error;

            if (string.IsNullOrWhiteSpace(feedback.DetailMessage))
            {
                return false;
            }

            if (IsSuppressedStoreEventFeedback(feedback))
            {
                return false;
            }

            string code = feedback.ActionSummary ?? string.Empty;
            if (code == "CUSTOMER_QUESTION_WRONG")
            {
                return false;
            }

            // 음성 인식 실패·미지원 명령·담배 오선택·시스템/이동 오류·감정 거부(대사 없음)는 오류 로그로 기록한다.
            if (feedback.Kind == CommandFeedbackKind.RecognitionFailed ||
                feedback.Kind == CommandFeedbackKind.SystemOrMoveError ||
                feedback.Kind == CommandFeedbackKind.RefusedByEmotion)
            {
                speakerLabel = "오류";
                senderKind = ChatLogSenderKind.Error;
                return true;
            }

            return false;
        }

        public void RecordWorkSample(StaffWorkRole role, float stress, float deltaSeconds)
        {
            if (settlementSession == null || CurrentMode != UiScreenMode.InGame) return;
            settlementSession.RecordWorkSample(role, stress, deltaSeconds);
            RefreshTopBar();
        }

        public void RecordAngerRefusal()
        {
            if (settlementSession == null || CurrentMode != UiScreenMode.InGame) return;
            settlementSession.RecordAngerRefusal();
        }

        public void NotifyInventoryRevenueChanged()
        {
            RefreshTopBar();
        }

        public void NotifyEmployeeTaskCompleted(StaffWorkRole completedRole)
        {
            if (CurrentMode != UiScreenMode.InGame || completedRole == StaffWorkRole.Idle) return;
            EmployeeTaskCompleted?.Invoke(completedRole);
        }

        public DaySettlementResult CompleteDayAndShowSettlement(float endingStress)
        {
            if (isSettlementFadePending)
            {
                return lastSettlementResult;
            }

            if (settlementSession == null)
            {
                settlementSession = new DaySettlementSession(settlementSettings);
            }
            settlementSession.SetUseActualItemSalesOnly(useActualItemSalesOnly);

            if (inventoryManager == null)
            {
                inventoryManager = FindAnyObjectByType<StoreInventoryManager>();
                if (inventoryManager == null && Application.isPlaying)
                {
                    GameObject invObj = new GameObject("Store_InventoryManager");
                    inventoryManager = invObj.AddComponent<StoreInventoryManager>();
                }
            }

            CloseSettingsPanel();
            ClosePauseMenu();
            CloseCommandOverlay();
            RestoreTimeScale();

            int itemSalesWon = inventoryManager != null ? inventoryManager.TodayRevenueWon : 0;
            int cumulativeSalesWon = inventoryManager != null ? inventoryManager.CumulativeRevenueWon : itemSalesWon;
            int todayUnitsSold = inventoryManager != null ? inventoryManager.TodayUnitsSold : 0;
            string inventoryDetailReport = inventoryManager != null
                ? inventoryManager.BuildSettlementDetailText(int.MaxValue)
                : null;
            if (AppendDaySettlementDetails != null)
            {
                var additionalDetails = new StringBuilder();
                AppendDaySettlementDetails.Invoke(additionalDetails);
                if (additionalDetails.Length > 0)
                    inventoryDetailReport = additionalDetails.AppendLine().Append(inventoryDetailReport).ToString();
            }

            DaySettlementResult result = settlementSession.SettleOnce(endingStress, itemSalesWon);
            lastSettlementResult = result;
            dailyClosingStressByDay[Mathf.Max(1, result.DayNumber)] = StressRules.ClampStat(result.EndingStress);
            remainingDaySeconds = totalDaySeconds > 0f ? totalDaySeconds : settlementSettings.DayDurationSeconds;
            ResetTimeSystemForDayEnd(resetLobbyClockToMorning: true);

            // 목표 매출 미달(사출 엔딩) 또는 스트레스 100 초과 시 정산 영수증 화면을 거치지 않고 일차 종료 즉시 엔딩 화면으로 직행
            bool isTargetShortfall = result.OutcomeGrade == DayOutcomeGrade.FailedTargetShortfall;
            bool isStressOverflow = endingStress >= StoreEndingRules.StressOverflowThreshold;
            if (isTargetShortfall || isStressOverflow)
            {
                isWaitingSettlementReceiptPrint = false;
                ShowEndingScreen();
                return result;
            }

            // 일차 종료 후 정산 씬(포스기)으로 넘어가기 전 화면 페이드 아웃 → 암전 상태에서 정산 씬 전환 → 페이드 인
            StartFadeTransition(
                () =>
                {
                    isSettlementFadePending = false;
                    CurrentMode = UiScreenMode.Settlement;
                    SyncTimeSystemPauseState();

                    if (lobbyPanel != null) lobbyPanel.SetVisible(false);
                    if (personaSetupPanel != null) personaSetupPanel.SetVisible(false);
                    if (inGameHud != null) inGameHud.SetVisible(false);
                    if (employeeSettlementPanel != null) employeeSettlementPanel.SetVisible(false);
                    if (endingPanel != null) endingPanel.SetVisible(false);
                    if (settlementPanel != null)
                    {
                        bool isFinalDay = result.DayNumber >= Mathf.Max(1, maxPlayableDays);
                        settlementPanel.SetVisible(true);
                        settlementPanel.RenderResult(
                            result,
                            itemSalesWon,
                            cumulativeSalesWon,
                            todayUnitsSold,
                            inventoryDetailReport,
                            isFinalDay);
                    }

                    // 정산 신(포스기 대기 화면)에서는 브금을 끄고, 영수증을 출력할 때 정산 브금을 재생한다.
                    isWaitingSettlementReceiptPrint = true;
                    SyncBgmForCurrentState();
                    AcquireScreenLock("SettlementScreen");
                },
                dayBannerText: null,
                fadeOutOverride: settlementFadeOutSeconds,
                holdOverride: settlementFadeHoldSeconds,
                fadeInOverride: settlementFadeInSeconds);
            if (activeFadeCoroutine != null)
            {
                isSettlementFadePending = true;
            }

            return result;
        }

        public void ShowEndingScreen()
        {
            if (isEndingFadePending)
            {
                return;
            }

            bool wasAlreadyEndingVisible = IsEndingVisible;
            CloseSettingsPanel();
            ClosePauseMenu();
            CloseCommandOverlay();
            RestoreTimeScale();

            isWaitingSettlementReceiptPrint = false;

            float? averageClosingStress = null;
            int recordedStressDays = 0;
            if (TryGetAverageClosingStress(out float computedAverageStress, out int stressDayCount))
            {
                averageClosingStress = computedAverageStress;
                recordedStressDays = stressDayCount;
            }

            StoreEndingReport report = StoreEndingRules.EvaluateAndBuildReport(
                lastSettlementResult,
                CurrentPersona,
                averageClosingStress,
                recordedStressDays);

            if (wasAlreadyEndingVisible)
            {
                CurrentMode = UiScreenMode.Settlement;
                SyncTimeSystemPauseState();
                HidePreEndingPanelsForEnding();
                PresentEndingReport(report, wasAlreadyEndingVisible: true, revealLeadSeconds: 0f);
                return;
            }

            float revealLead = endingFadeHoldSeconds + endingFadeInSeconds * 0.62f;
            StartFadeTransition(
                () =>
                {
                    isEndingFadePending = false;
                    CurrentMode = UiScreenMode.Settlement;
                    SyncTimeSystemPauseState();
                    HidePreEndingPanelsForEnding();
                    PresentEndingReport(report, wasAlreadyEndingVisible: false, revealLeadSeconds: revealLead);
                },
                dayBannerText: null,
                fadeOutOverride: endingFadeOutSeconds,
                holdOverride: endingFadeHoldSeconds,
                fadeInOverride: endingFadeInSeconds);
            if (activeFadeCoroutine != null)
            {
                isEndingFadePending = true;
            }
        }

        public void TriggerSpecialEnding(StoreEndingType endingType)
        {
            if (settlementSession == null)
            {
                settlementSession = new DaySettlementSession(settlementSettings);
            }

            CancelActiveFadeTransition();
            CloseSettingsPanel();
            ClosePauseMenu();
            CloseCommandOverlay();
            RestoreTimeScale();

            isWaitingSettlementReceiptPrint = false;
            remainingDaySeconds = totalDaySeconds > 0f ? totalDaySeconds : settlementSettings.DayDurationSeconds;
            ResetTimeSystemForDayEnd(resetLobbyClockToMorning: true);

            bool usesSalesTarget = settlementSession.TargetSalesRevenueWon > 0;
            int todayRevWon = inventoryManager != null ? inventoryManager.TodayRevenueWon : 0;
            int actualWon = usesSalesTarget
                ? todayRevWon
                : settlementSession.StartingBalanceWon + todayRevWon;
            int targetWon = usesSalesTarget
                ? settlementSession.TargetSalesRevenueWon
                : settlementSession.TargetBalanceWon;
            float effectiveStress = endingType == StoreEndingType.BadEnding2_StressOverflow
                ? Mathf.Max(lastEmployeeSnapshot.Stress, StoreEndingRules.StressOverflowThreshold)
                : (endingType == StoreEndingType.NormalEnding2_SuccessHighStress
                    ? Mathf.Clamp(Mathf.Max(lastEmployeeSnapshot.Stress, StoreEndingRules.BadStressEndingThreshold + 18f), StoreEndingRules.BadStressEndingThreshold, 95f)
                    : (endingType == StoreEndingType.NormalEnding1_SuccessLowStress
                        ? Mathf.Min(lastEmployeeSnapshot.Stress, 28f)
                        : lastEmployeeSnapshot.Stress));
            int effectiveActualWon = (endingType == StoreEndingType.NormalEnding1_SuccessLowStress ||
                                      endingType == StoreEndingType.NormalEnding2_SuccessHighStress)
                ? Mathf.Max(actualWon, targetWon)
                : actualWon;

            StoreEndingReport report = StoreEndingRules.BuildReport(
                endingType,
                CurrentPersona,
                effectiveStress,
                effectiveActualWon,
                targetWon,
                usesSalesTarget);

            float revealLead = endingFadeHoldSeconds + endingFadeInSeconds * 0.62f;
            StartFadeTransition(
                () =>
                {
                    isEndingFadePending = false;
                    CurrentMode = UiScreenMode.Settlement;
                    SyncTimeSystemPauseState();
                    HidePreEndingPanelsForEnding();
                    PresentEndingReport(report, wasAlreadyEndingVisible: false, revealLeadSeconds: revealLead);
                },
                dayBannerText: null,
                fadeOutOverride: endingFadeOutSeconds,
                holdOverride: endingFadeHoldSeconds,
                fadeInOverride: endingFadeInSeconds);
            if (activeFadeCoroutine != null)
            {
                isEndingFadePending = true;
            }
        }

        private void HidePreEndingPanelsForEnding()
        {
            if (lobbyPanel != null) lobbyPanel.SetVisible(false);
            if (personaSetupPanel != null) personaSetupPanel.SetVisible(false);
            if (inGameHud != null) inGameHud.SetVisible(false);
            if (settlementPanel != null) settlementPanel.SetVisible(false);
            if (employeeSettlementPanel != null) employeeSettlementPanel.SetVisible(false);
        }

        private void PresentEndingReport(StoreEndingReport report, bool wasAlreadyEndingVisible, float revealLeadSeconds = 0f)
        {
            bool isFailure = EndingPanelPresenter.IsFailureEnding(report.EndingType);
            gameOverDay = isFailure ? CurrentDayNumber : 0;
            bool canRetryCurrent = isFailure && dayStartCheckpoints.ContainsKey(gameOverDay);
            bool canRetryPrevious = isFailure && gameOverDay > 1 && dayStartCheckpoints.ContainsKey(gameOverDay - 1);
            Action<GameOverRetryChoice> onRetry = isFailure ? HandleGameOverRetry : null;
            if (endingPanel != null)
            {
                endingPanel.RenderReport(report);
                endingPanel.ConfigureRetryOptions(gameOverDay, canRetryCurrent, canRetryPrevious, onRetry);
            }

            if (StoreEndingCinematicDirector.SupportsCinematic(report.EndingType))
            {
                if (endingPanel != null)
                {
                    endingPanel.SetVisible(false);
                }

                EnsureEndingCinematicDirector().PlayCinematic(
                    report,
                    CurrentPersona,
                    lastEmployeeSnapshot.Stress,
                    lastEmployeeAiDialogue,
                    ToggleEndingReportFromCinematic,
                    ShowLobby,
                    () => endingPanel != null && endingPanel.IsVisible,
                    initialRevealDelaySeconds: revealLeadSeconds,
                    retryDayNumber: gameOverDay,
                    canRetryCurrent: canRetryCurrent,
                    canRetryPrevious: canRetryPrevious,
                    onRetry: onRetry);
            }
            else
            {
                StopEndingCinematic();
                if (endingPanel != null)
                {
                    endingPanel.SetVisible(true);
                }
            }

            if (!wasAlreadyEndingVisible)
            {
                activeAudioPlayer?.PlaySfx(isFailure ? StoreSfxId.ReactionRefuseOrCrisis : StoreSfxId.PaperFlip);
            }

            SyncBgmForCurrentState();
            AcquireScreenLock("EndingScreen");
        }

        private StoreEndingCinematicDirector EnsureEndingCinematicDirector()
        {
            if (endingCinematicDirector != null)
            {
                return endingCinematicDirector;
            }

            endingCinematicDirector = GetComponent<StoreEndingCinematicDirector>();
            if (endingCinematicDirector == null)
            {
                endingCinematicDirector = gameObject.AddComponent<StoreEndingCinematicDirector>();
            }
            return endingCinematicDirector;
        }

        private void StopEndingCinematic()
        {
            if (cameraBlackoutQuad != null && cameraBlackoutQuad.transform.parent != transform)
            {
                cameraBlackoutQuad.transform.SetParent(transform, false);
            }

            if (endingCinematicDirector != null && endingCinematicDirector.IsPlaying)
            {
                endingCinematicDirector.StopAndRestore();
            }
        }

        private void ToggleEndingReportFromCinematic()
        {
            if (endingPanel == null) return;
            bool nextVisible = !endingPanel.IsVisible;
            endingPanel.SetVisible(nextVisible);
            endingCinematicDirector?.RefreshHudVisibility();
        }

        private void HandleEndingViewCinematicRequested()
        {
            if (endingPanel == null) return;
            if (!StoreEndingCinematicDirector.SupportsCinematic(endingPanel.CurrentEndingType)) return;

            StartFadeTransition(
                () =>
                {
                    if (endingPanel != null)
                    {
                        endingPanel.SetVisible(false);
                    }
                    endingCinematicDirector?.RefreshHudVisibility();
                },
                dayBannerText: null,
                fadeOutOverride: 0.16f,
                holdOverride: 0.05f,
                fadeInOverride: 0.60f);
        }

        private void HandleEndingPreviewSelected(StoreEndingType endingType, StoreEndingReport report)
        {
            gameOverDay = 0;
            const float previewHold = 0.06f;
            const float previewFadeIn = 0.72f;
            float revealLead = previewHold + previewFadeIn * 0.62f;

            StartFadeTransition(
                () =>
                {
                    if (StoreEndingCinematicDirector.SupportsCinematic(endingType))
                    {
                        EnsureEndingCinematicDirector().PlayCinematic(
                            report,
                            CurrentPersona,
                            lastEmployeeSnapshot.Stress,
                            lastEmployeeAiDialogue,
                            ToggleEndingReportFromCinematic,
                            ShowLobby,
                            () => endingPanel != null && endingPanel.IsVisible,
                            initialRevealDelaySeconds: revealLead);
                        endingCinematicDirector?.RefreshHudVisibility();
                    }
                    else
                    {
                        StopEndingCinematic();
                    }

                    SyncBgmForCurrentState();
                },
                dayBannerText: null,
                fadeOutOverride: 0f,
                holdOverride: previewHold,
                fadeInOverride: previewFadeIn);
        }

        public void JumpToDayForDebug(int dayNumber)
        {
            int targetDay = DailyEventRules.ClampDay(dayNumber);
            if (maxPlayableDays < DailyEventRules.MaxCampaignDays)
            {
                maxPlayableDays = DailyEventRules.MaxCampaignDays;
            }

            CancelActiveFadeTransition();
            if (settlementSession == null)
            {
                settlementSession = new DaySettlementSession(settlementSettings);
            }
            settlementSession.SetUseActualItemSalesOnly(useActualItemSalesOnly);

            bool wasLobbyOrEnding = CurrentMode != UiScreenMode.InGame;
            if (wasLobbyOrEnding)
            {
                PersonaConfirmed?.Invoke(CurrentPersona);
            }

            int startBalance = settlementSettings.StartingBalanceWon;
            if (targetDay > 1 && startBalance == 0)
            {
                // Match a previous day that met its target before paying the employee.
                int dailyWageWon = EmployeePersonaPresets.ComputeDailyOperatingCostWon(CurrentPersona.HourlyWageWon);
                startBalance = ComputeTargetBalanceForDay(targetDay - 1) - dailyWageWon;
            }

            StartDayInternal(targetDay, startBalance, settlementSettings.DayDurationSeconds, playDoorChime: false);
            PushCommandFeedback(new VoiceCommandFeedback(
                CommandFeedbackKind.Info,
                string.Empty,
                $"DEBUG_DAY_{targetDay}",
                $"[디버그 일차 점프] {DailyEventRules.BuildDayFeatureSummary(targetDay)}"), playFeedbackSfx: false);
        }

        public void SetWeatherRainOverride(bool? isRain)
        {
            ResolveTimeSystem();
            if (timeEnvironmentController == null) return;
            timeEnvironmentController.IsRain = isRain ?? StoreDayTimeRules.ShouldRainForDay(CurrentDayNumber, enableDay2Or3RainEvent);
        }

        private void HandleSettlementPosPrintRequested()
        {
            if (!isWaitingSettlementReceiptPrint) return;
            isWaitingSettlementReceiptPrint = false;
            SyncBgmForCurrentState();
        }

        private int ComputeTargetBalanceForDay(int dayNumber)
        {
            int safeDay = Mathf.Max(1, dayNumber);
            if (dailyTargetBalancesWon != null && dailyTargetBalancesWon.Length > 0)
            {
                if (safeDay <= dailyTargetBalancesWon.Length && dailyTargetBalancesWon[safeDay - 1] > 0)
                {
                    return dailyTargetBalancesWon[safeDay - 1];
                }

                int lastVal = dailyTargetBalancesWon[dailyTargetBalancesWon.Length - 1];
                if (lastVal > 0)
                {
                    return lastVal + (safeDay - dailyTargetBalancesWon.Length) * 25000;
                }
            }

            return DaySettlementSettings.ResolveCumulativeTargetBalanceForDay(safeDay);
        }

        public void ToggleCommandOverlay()
        {
            if (CurrentMode != UiScreenMode.InGame || IsPauseMenuOpen || IsSettingsOpen ||
                isTransitionFading || IsOnboardingBlocking || StoreStartupLoadingWarmup.IsWarmingUp ||
                commandOverlay == null) return;
            if (commandOverlay.IsOpen) CloseCommandOverlay();
            else OpenCommandOverlay();
        }

        public void OpenCommandOverlay()
        {
            if (CurrentMode != UiScreenMode.InGame ||
                isTransitionFading || IsOnboardingBlocking || StoreStartupLoadingWarmup.IsWarmingUp ||
                commandOverlay == null) return;
            bool wasOpen = commandOverlay.IsOpen;
            commandOverlay.SetOpen(true);
            if (!wasOpen)
            {
                activeAudioPlayer?.PlaySfx(StoreSfxId.UiPopupOpenClose);
            }
            if (overlayLockToken == null)
            {
                overlayLockToken = TryAcquireGateLock("CommandOverlayUI");
            }
        }

        public void CloseCommandOverlay()
        {
            bool wasOpen = commandOverlay != null && commandOverlay.IsOpen;
            if (commandOverlay != null)
            {
                commandOverlay.SetOpen(false);
            }
            if (wasOpen)
            {
                activeAudioPlayer?.PlaySfx(StoreSfxId.UiPopupOpenClose);
            }
            ReleaseOverlayLock();
        }

        public void OpenPauseMenu()
        {
            if (CurrentMode != UiScreenMode.InGame ||
                isTransitionFading || IsOnboardingBlocking || StoreStartupLoadingWarmup.IsWarmingUp ||
                pausePanel == null) return;
            CloseCommandOverlay();
            bool wasOpen = pausePanel.IsOpen;
            pausePanel.SetOpen(true);
            if (!wasOpen)
            {
                pauseOpenedFrame = Time.frameCount;
                activeAudioPlayer?.PlaySfx(StoreSfxId.UiPopupOpenClose);
            }
            Time.timeScale = 0f;
            SyncTimeSystemPauseState();
            if (pauseLockToken == null)
            {
                pauseLockToken = TryAcquireGateLock("PauseMenuUI");
            }
        }

        public void ClosePauseMenu()
        {
            bool wasOpen = pausePanel != null && pausePanel.IsOpen;
            if (pausePanel != null)
            {
                pausePanel.SetOpen(false);
            }
            if (wasOpen)
            {
                activeAudioPlayer?.PlaySfx(StoreSfxId.UiPopupOpenClose);
            }
            ReleasePauseLock();
            RestoreTimeScale();
            SyncTimeSystemPauseState();
        }

        public void OpenSettingsPanel()
        {
            if (settingsPanel == null) return;
            bool wasOpen = settingsPanel.IsOpen;
            settingsPanel.SetOpen(true);
            if (!wasOpen)
            {
                activeAudioPlayer?.PlaySfx(StoreSfxId.UiPopupOpenClose);
            }
            SyncTimeSystemPauseState();
            if (settingsLockToken == null)
            {
                settingsLockToken = TryAcquireGateLock("SettingsPanelUI");
            }
        }

        public void CloseSettingsPanel()
        {
            bool wasOpen = settingsPanel != null && settingsPanel.IsOpen;
            if (settingsPanel != null)
            {
                settingsPanel.SetOpen(false);
            }
            if (wasOpen)
            {
                activeAudioPlayer?.PlaySfx(StoreSfxId.UiPopupOpenClose);
            }
            ReleaseSettingsLock();
            SyncTimeSystemPauseState();
        }

        private void HandleGlobalEscapeHotkey()
        {
            Keyboard kb = Keyboard.current;
            if (kb == null) return;

            bool escapePressed = kb.escapeKey.wasPressedThisFrame;
            bool pauseKeyPressed = CurrentMode == UiScreenMode.InGame &&
                                   !IsCommandOverlayOpen &&
                                   !IsSettingsOpen &&
                                   kb.pKey.wasPressedThisFrame;

            if (!escapePressed && !pauseKeyPressed) return;

            if (escapePressed && IsSettingsOpen)
            {
                CloseSettingsPanel();
                return;
            }

            if (escapePressed && IsPersonaSetupOpen)
            {
                ShowLobby();
                return;
            }

            if (escapePressed && IsEndingCinematicPlaying && endingPanel != null && endingPanel.IsVisible)
            {
                ToggleEndingReportFromCinematic();
                return;
            }

            if (CurrentMode != UiScreenMode.InGame) return;

            if (escapePressed && IsCommandOverlayOpen)
            {
                CloseCommandOverlay();
                return;
            }

            if (pausePanel != null)
            {
                if (pauseOpenedFrame == Time.frameCount) return;
                if (IsPauseMenuOpen) ClosePauseMenu();
                else OpenPauseMenu();
            }
        }

        private void HandleInGameHotkeys()
        {
            Keyboard kb = Keyboard.current;
            if (kb == null) return;

            if (kb.tabKey.wasPressedThisFrame)
            {
                ToggleCommandOverlay();
            }
            else if (kb.vKey.wasPressedThisFrame && !IsCommandOverlayOpen)
            {
                VoiceRecordToggleRequested?.Invoke();
            }
            else if (kb.gKey.wasPressedThisFrame && !IsCommandOverlayOpen)
            {
                ToggleEmployeeStatusCardFold();
            }
            else if (kb.qKey.wasPressedThisFrame && !IsCommandOverlayOpen)
            {
                ToggleStoreMapFold();
            }
            else if (kb.hKey.wasPressedThisFrame && !IsCommandOverlayOpen)
            {
                ToggleChatHistoryDrawer();
            }
        }

        public void NotifyEventReputationPenalty(string reasonCategory, float penaltyPoints)
        {
            if (penaltyPoints <= 0f) return;
            EventReputationPenaltyRecorded?.Invoke(
                string.IsNullOrWhiteSpace(reasonCategory) ? "돌발 이벤트 미처리" : reasonCategory,
                penaltyPoints);
        }

        public void ToggleEmployeeStatusCardFold()
        {
            if (inGameHud == null || CurrentMode != UiScreenMode.InGame) return;
            inGameHud.ToggleEmployeeCardCollapsed();
            activeAudioPlayer?.PlaySfx(StoreSfxId.PaperFlip);
        }

        public void ToggleStoreMapFold()
        {
            if (inGameHud == null || CurrentMode != UiScreenMode.InGame) return;
            inGameHud.ToggleStoreMapCollapsed();
            activeAudioPlayer?.PlaySfx(StoreSfxId.PaperFlip);
        }

        public void ToggleChatHistoryDrawer()
        {
            if (inGameHud == null || CurrentMode != UiScreenMode.InGame) return;
            inGameHud.ToggleChatHistoryExpanded();
            activeAudioPlayer?.PlaySfx(StoreSfxId.UiPopupOpenClose);
        }

        private void RefreshTopBar()
        {
            if (inGameHud == null || settlementSession == null) return;
            if (inventoryManager == null)
            {
                inventoryManager = FindAnyObjectByType<StoreInventoryManager>();
            }
            int itemSalesWon = inventoryManager != null ? inventoryManager.DisplayedTodayRevenueWon : 0;
            int itemUnitsSold = inventoryManager != null ? inventoryManager.DisplayedTodayUnitsSold : 0;
            int liveTodaySalesWon = settlementSession.EstimateLiveGrossSalesWon() + itemSalesWon;
            int liveEstimatedBalance = settlementSession.StartingBalanceWon + liveTodaySalesWon;
            bool usesSalesTarget = settlementSession.TargetSalesRevenueWon > 0;
            int displayedTargetWon = usesSalesTarget
                ? settlementSession.TargetSalesRevenueWon
                : settlementSession.TargetBalanceWon;
            float? explicitGameHour = businessTimeController != null &&
                                      (businessTimeController.Clock.Phase == BusinessPhase.Open ||
                                       businessTimeController.Clock.Phase == BusinessPhase.Closing)
                ? businessTimeController.GameHour
                : (float?)null;
            inGameHud.UpdateTopBar(
                settlementSession.DayNumber,
                remainingDaySeconds,
                usesSalesTarget ? liveTodaySalesWon : liveEstimatedBalance,
                displayedTargetWon,
                totalDaySeconds,
                explicitGameHour,
                liveTodaySalesWon,
                itemUnitsSold,
                isSalesTargetMode: usesSalesTarget,
                displayedAssetBalanceWon: liveEstimatedBalance);
        }

        private void ResolveTimeSystem()
        {
            if (businessTimeController == null)
            {
                businessTimeController = FindAnyObjectByType<BusinessTimeController>();
            }

            if (timeEnvironmentController == null)
            {
                if (businessTimeController != null)
                {
                    timeEnvironmentController = businessTimeController.GetComponent<TimeEnvironmentController>();
                }

                if (timeEnvironmentController == null)
                {
                    timeEnvironmentController = FindAnyObjectByType<TimeEnvironmentController>();
                }
            }

            if (Application.isPlaying && businessTimeController == null)
            {
                TryBootstrapRuntimeTimeSystem();
            }
        }

        private void TryBootstrapRuntimeTimeSystem()
        {
            Camera viewCam = Camera.main != null ? Camera.main : FindAnyObjectByType<Camera>();
            Light dirLight = RenderSettings.sun;
            if (dirLight == null || dirLight.type != LightType.Directional)
            {
                Light[] lights = FindObjectsByType<Light>();
                for (int i = 0; i < lights.Length; i++)
                {
                    if (lights[i] != null && lights[i].type == LightType.Directional)
                    {
                        dirLight = lights[i];
                        break;
                    }
                }
            }

            if (viewCam == null || dirLight == null) return;

            viewCam.clearFlags = CameraClearFlags.Skybox;
            if (viewCam.farClipPlane < 1000f)
            {
                viewCam.farClipPlane = 1000f;
            }

            GameObject timeRoot = new GameObject("Time System (Runtime)");
            timeRoot.SetActive(false);

            businessTimeController = timeRoot.AddComponent<BusinessTimeController>();
            timeRoot.AddComponent<DayNightPresenter>();
            timeRoot.AddComponent<CelestialBodyPresenter>();
            RainWeatherController rainCtrl = timeRoot.AddComponent<RainWeatherController>();
            rainCtrl.isRain = false;
            timeRoot.AddComponent<TimeSkyExposure>();
            timeEnvironmentController = timeRoot.AddComponent<TimeEnvironmentController>();
            timeEnvironmentController.Configure(dirLight, viewCam);

            timeRoot.SetActive(true);
            ownsFallbackExternalClock = businessTimeController.AcquireExternalClock();
        }

        private void PrepareTimeSystemForDayStart(int dayNumber)
        {
            ResolveTimeSystem();
            if (businessTimeController != null)
            {
                businessTimeController.ClearAmbientPreview();
                businessTimeController.Clock.IsPaused = false;
                if (businessTimeController.Clock.Phase == BusinessPhase.Open)
                {
                    businessTimeController.Clock.CancelDay(businessTimeController.Clock.DayId);
                }
                else if (businessTimeController.Clock.Phase == BusinessPhase.Closing)
                {
                    businessTimeController.Clock.ConfirmSettlement(businessTimeController.Clock.DayId);
                }

                if (ownsFallbackExternalClock)
                {
                    int nextDayId = businessTimeController.Clock.DayId + 1;
                    if (businessTimeController.BeginDay(nextDayId))
                    {
                        fallbackActiveTimeDayId = nextDayId;
                    }
                }
            }

            if (timeEnvironmentController != null)
            {
                timeEnvironmentController.IsRain = StoreDayTimeRules.ShouldRainForDay(dayNumber, enableDay2Or3RainEvent);
            }
        }

        private void ResetTimeSystemForDayEnd(bool resetLobbyClockToMorning)
        {
            ResolveTimeSystem();
            if (resetLobbyClockToMorning)
            {
                lobbyAmbientElapsedSeconds = 0f;
            }

            if (businessTimeController != null)
            {
                businessTimeController.Clock.IsPaused = false;
                if (businessTimeController.Clock.Phase == BusinessPhase.Open)
                {
                    businessTimeController.Clock.CancelDay(businessTimeController.Clock.DayId);
                }
                else if (businessTimeController.Clock.Phase == BusinessPhase.Closing)
                {
                    businessTimeController.Clock.ConfirmSettlement(businessTimeController.Clock.DayId);
                }

                fallbackActiveTimeDayId = 0;

                // 일차가 종료되거나 메인 로비로 복귀할 때마다 이전 영업 시각을 08:00 아침으로 초기화한다.
                businessTimeController.SetAmbientPreview(0f, 0f);
            }

            if (timeEnvironmentController != null)
            {
                timeEnvironmentController.IsRain = false;
            }
        }

        private void TickLobbyAmbientTime()
        {
            if (CurrentMode != UiScreenMode.Lobby ||
                IsEndingCinematicPlaying ||
                IsEndingVisible ||
                isTransitionFading ||
                StoreStartupLoadingWarmup.IsWarmingUp)
            {
                return;
            }

            if (businessTimeController == null)
            {
                ResolveTimeSystem();
            }

            if (businessTimeController == null)
            {
                return;
            }

            float cycleSeconds = Mathf.Max(10f, lobbyDayCycleSeconds);
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            lobbyAmbientElapsedSeconds += dt;
            float normalizedProgress = Mathf.Repeat(lobbyAmbientElapsedSeconds / cycleSeconds, 1f);
            float elapsedGameHours = (lobbyAmbientElapsedSeconds / cycleSeconds) * 24f;
            businessTimeController.Clock.IsPaused = false;
            businessTimeController.SetAmbientPreview(normalizedProgress, elapsedGameHours);
        }

        private void SyncTimeSystemPauseState()
        {
            if (businessTimeController == null) return;
            bool shouldPauseClock = isTransitionFading ||
                                    StoreStartupLoadingWarmup.IsWarmingUp ||
                                    (CurrentMode == UiScreenMode.InGame && (IsPauseMenuOpen || IsSettingsOpen));
            businessTimeController.Clock.IsPaused = shouldPauseClock;
        }

        private void ResolveAudioPlayer()
        {
            if (activeAudioPlayer != null) return;

            if (audioManager == null)
            {
                audioManager = GetComponentInChildren<StoreAudioManager>(true);
            }

            if (audioManager == null)
            {
                GameObject audioObj = new GameObject("StoreAudioManager");
                audioObj.transform.SetParent(transform, false);
                audioManager = audioObj.AddComponent<StoreAudioManager>();
            }

            activeAudioPlayer = audioManager;
        }

        private StoreBgmTrack ResolveTargetBgmForCurrentState()
        {
            if (CurrentMode == UiScreenMode.InGame)
            {
                float stress = lastEmployeeSnapshot.Stress;
                isCrisisBgmLatched = stress >= StressRules.AngerThreshold;
                return isCrisisBgmLatched ? StoreBgmTrack.DayCrisis : StoreBgmTrack.DayNormal;
            }

            isCrisisBgmLatched = false;
            return StoreAudioRules.ResolveBgmForState(CurrentMode, lastEmployeeSnapshot.Stress);
        }

        private void SyncBgmForCurrentState()
        {
            if (activeAudioPlayer == null) return;

            if (isDayBannerAudioHold)
            {
                return;
            }

            if (CurrentMode == UiScreenMode.Settlement && isWaitingSettlementReceiptPrint)
            {
                activeAudioPlayer.StopBgm();
                return;
            }

            if ((IsEndingCinematicPlaying && endingCinematicDirector != null) ||
                (IsEndingVisible && endingPanel != null))
            {
                // 진엔딩을 포함한 모든 엔딩 시네마틱·리포트 화면에서는 연출 몰입을 위해 BGM을 끈다.
                activeAudioPlayer.StopBgm();
                return;
            }

            if (onboardingController != null && onboardingController.IsBootIntroActive)
            {
                activeAudioPlayer.PlayBgm(StoreBgmTrack.None);
                return;
            }

            StoreBgmTrack targetTrack = ResolveTargetBgmForCurrentState();
            activeAudioPlayer.PlayBgm(targetTrack);
        }

        private void ResolveCursorLockGate()
        {
            if (externalCursorLockGateComponent is ICursorLockGate injectedGate)
            {
                activeLockGate = injectedGate;
                if (standaloneFallbackGate != null)
                {
                    standaloneFallbackGate.SetApplyUnityCursorState(false);
                }
                return;
            }

            activeLockGate = standaloneFallbackGate;
        }

        private void AcquireScreenLock(string reason)
        {
            ReleaseScreenLock();
            screenLockToken = TryAcquireGateLock(reason);
            pendingScreenLockReason = screenLockToken == null ? reason : null;
        }

        private void FlushPendingScreenLock()
        {
            if (CurrentMode == UiScreenMode.InGame)
            {
                pendingScreenLockReason = null;
                return;
            }

            if (screenLockToken != null)
            {
                pendingScreenLockReason = null;
                return;
            }

            string reason = !string.IsNullOrEmpty(pendingScreenLockReason)
                ? pendingScreenLockReason
                : (CurrentMode == UiScreenMode.Settlement ? "SettlementScreen" : "LobbyScreen");
            screenLockToken = TryAcquireGateLock(reason);
            if (screenLockToken != null)
            {
                pendingScreenLockReason = null;
            }
        }

        private IDisposable TryAcquireGateLock(string reason)
        {
            ResolveCursorLockGate();
            if (activeLockGate == null) return null;

            try
            {
                return activeLockGate.AcquireLock(reason);
            }
            catch (InvalidOperationException)
            {
                // PlayerUiCursorLockAdapter.Awake()가 아직 실행되기 전(OnEnable 타이밍)이면
                // Start()/Update()에서 자동으로 재시도해 커서 잠금을 안전하게 획득한다.
                return null;
            }
        }

        private void ReleaseScreenLock()
        {
            pendingScreenLockReason = null;
            if (screenLockToken == null) return;
            screenLockToken.Dispose();
            screenLockToken = null;
        }

        private void ReleaseOverlayLock()
        {
            if (overlayLockToken == null) return;
            overlayLockToken.Dispose();
            overlayLockToken = null;
        }

        private void ReleasePauseLock()
        {
            if (pauseLockToken == null) return;
            pauseLockToken.Dispose();
            pauseLockToken = null;
        }

        private void ReleaseSettingsLock()
        {
            if (settingsLockToken == null) return;
            settingsLockToken.Dispose();
            settingsLockToken = null;
        }

        private void AcquireTransitionLock(string reason)
        {
            ReleaseTransitionLock();
            transitionLockToken = TryAcquireGateLock(reason);
        }

        private void ReleaseTransitionLock()
        {
            if (transitionLockToken == null) return;
            transitionLockToken.Dispose();
            transitionLockToken = null;
        }

        private static void RestoreTimeScale()
        {
            if (Time.timeScale == 0f)
            {
                Time.timeScale = 1f;
            }
        }

        private void ReapplyCurrentLocks()
        {
            if (CurrentMode == UiScreenMode.Lobby)
            {
                AcquireScreenLock("LobbyScreen");
            }
            else if (CurrentMode == UiScreenMode.Settlement)
            {
                AcquireScreenLock("SettlementScreen");
            }

            if (isTransitionFading && activeLockGate != null)
            {
                transitionLockToken = activeLockGate.AcquireLock("ScreenTransitionFade");
            }

            if (IsCommandOverlayOpen && activeLockGate != null)
            {
                overlayLockToken = activeLockGate.AcquireLock("CommandOverlayUI");
            }

            if (IsPauseMenuOpen && activeLockGate != null)
            {
                pauseLockToken = activeLockGate.AcquireLock("PauseMenuUI");
            }

            if (IsSettingsOpen && activeLockGate != null)
            {
                settingsLockToken = activeLockGate.AcquireLock("SettingsPanelUI");
            }
        }

        private void HandleLobbyStartClicked()
        {
            if (isTransitionFading || IsOnboardingBlocking) return;
            ShowPersonaSetup();
        }

        public void SetPersonaConfirmEvaluator(IPersonaConfirmEvaluator evaluator)
        {
            personaConfirmEvaluator = evaluator;
            if (personaSetupPanel != null)
            {
                personaSetupPanel.SetConfirmEvaluator(evaluator);
            }
        }

        private void HandlePersonaConfirmStartClicked(EmployeePersonaSetupData persona)
        {
            if (isTransitionFading || IsOnboardingBlocking) return;

            StartFadeTransition(() =>
            {
                CurrentPersona = persona;
                if (settlementSession == null)
                {
                    settlementSession = new DaySettlementSession(settlementSettings);
                }
                settlementSession.SetUseActualItemSalesOnly(useActualItemSalesOnly);

                // 일급은 영업 종료 목표 판정 이후 [알바 일급 정산] 화면에서 차감하므로 영업 중 고정비는 0으로 유지
                settlementSession.SetFixedOperatingCostWon(0);

                EmotionStatRates demoRates = EmotionStatRates.CreateDemoDefault();
                lastEmployeeSnapshot = new EmployeeHudSnapshot(
                    persona.EmployeeName,
                    persona.PersonalityTraits,
                    StaffWorkRole.Idle,
                    "IDLE",
                    StaffMoveBadge.Idle,
                    persona.Profile.InitialStress,
                    demoRates.InitialFatigue,
                    persona.Profile.Loyalty);

                PersonaConfirmed?.Invoke(persona);
                StartDayInternal(1, settlementSettings.StartingBalanceWon, settlementSettings.DayDurationSeconds, playDoorChime: false);
            }, dayBannerText: "1일차");
        }

        private void StartFadeTransition(
            Action onMidpoint,
            string dayBannerText = null,
            float? fadeOutOverride = null,
            float? holdOverride = null,
            float? fadeInOverride = null)
        {
            if (!isActiveAndEnabled || !Application.isPlaying)
            {
                onMidpoint?.Invoke();
                return;
            }

            CancelActiveFadeTransition();
            activeFadeCoroutine = StartCoroutine(RunFadeTransitionCoroutine(
                onMidpoint,
                dayBannerText,
                fadeOutOverride ?? transitionFadeOutSeconds,
                holdOverride ?? transitionFadeHoldSeconds,
                fadeInOverride ?? transitionFadeInSeconds));
        }

        private IEnumerator RunFadeTransitionCoroutine(
            Action onMidpoint,
            string dayBannerText,
            float fadeOutSeconds,
            float holdSeconds,
            float fadeInSeconds)
        {
            CanvasGroup fadeGroup = EnsureTransitionFadeOverlay();
            if (fadeGroup == null)
            {
                onMidpoint?.Invoke();
                activeFadeCoroutine = null;
                yield break;
            }

            isTransitionFading = true;
            AcquireTransitionLock("ScreenTransitionFade");
            SyncTimeSystemPauseState();
            fadeGroup.transform.SetAsLastSibling();
            fadeGroup.gameObject.SetActive(true);
            Canvas fadeCanvas = fadeGroup.GetComponent<Canvas>();
            if (fadeCanvas != null)
            {
                fadeCanvas.overrideSorting = true;
                fadeCanvas.sortingOrder = 32000;
            }
            fadeGroup.blocksRaycasts = true;

            if (transitionDayTitleGroup != null)
            {
                transitionDayTitleGroup.alpha = 0f;
                transitionDayTitleGroup.gameObject.SetActive(false);
            }

            // 1. 검은 화면 페이드 인 (화면 암전)
            float fadeOutDuration = Mathf.Max(0f, fadeOutSeconds);
            if (fadeOutDuration > 0.001f)
            {
                float elapsed = 0f;
                while (elapsed < fadeOutDuration)
                {
                    elapsed += Time.unscaledDeltaTime;
                    float t = Mathf.Clamp01(elapsed / fadeOutDuration);
                    float alpha = Mathf.SmoothStep(0f, 1f, t);
                    fadeGroup.alpha = alpha;
                    UpdateCameraBlackoutCurtain(alpha);
                    yield return null;
                }
            }
            fadeGroup.alpha = 1f;
            UpdateCameraBlackoutCurtain(1f);

            bool hasDayBanner = !string.IsNullOrWhiteSpace(dayBannerText) && transitionDayTitleGroup != null && transitionDayTitleText != null;
            if (hasDayBanner)
            {
                isDayBannerAudioHold = true;
                activeAudioPlayer?.StopBgm();
            }

            // 2. 암전 상태에서 다음 일차·카메라·상태 전환 수행 및 1일차 배너 뒤에서 셰이더 사전 워밍업 시작
            onMidpoint?.Invoke();
            UpdateCameraBlackoutCurtain(1f);
            SyncTimeSystemPauseState();

            bool startedWarmup = false;
            if (hasDayBanner && !StoreStartupLoadingWarmup.HasCompletedWarmup)
            {
                startedWarmup = StoreStartupLoadingWarmup.BeginSilentWarmup(this);
            }

            // 3. 검은 화면 위 'N일차' 텍스트 페이드 인 → 유지 → 페이드 아웃 (전환 효과음 단독 재생)
            if (hasDayBanner)
            {
                transitionDayTitleText.text = dayBannerText;
                transitionDayTitleGroup.alpha = 0f;
                transitionDayTitleGroup.gameObject.SetActive(true);
                activeAudioPlayer?.PlaySfx(StoreSfxId.DayTitleTransition, 1.0f);

                float titleIn = Mathf.Max(0f, dayTitleFadeInSeconds);
                if (titleIn > 0.001f)
                {
                    float elapsed = 0f;
                    while (elapsed < titleIn)
                    {
                        elapsed += Time.unscaledDeltaTime;
                        float t = Mathf.Clamp01(elapsed / titleIn);
                        transitionDayTitleGroup.alpha = Mathf.SmoothStep(0f, 1f, t);
                        yield return null;
                    }
                }
                transitionDayTitleGroup.alpha = 1f;

                float titleHold = Mathf.Max(0f, dayTitleHoldSeconds);
                if (titleHold > 0.001f)
                {
                    float elapsed = 0f;
                    while (elapsed < titleHold)
                    {
                        elapsed += Time.unscaledDeltaTime;
                        yield return null;
                    }
                }

                float titleOut = Mathf.Max(0f, dayTitleFadeOutSeconds);
                if (titleOut > 0.001f)
                {
                    float elapsed = 0f;
                    while (elapsed < titleOut)
                    {
                        elapsed += Time.unscaledDeltaTime;
                        float t = Mathf.Clamp01(elapsed / titleOut);
                        transitionDayTitleGroup.alpha = Mathf.SmoothStep(1f, 0f, t);
                        yield return null;
                    }
                }

                transitionDayTitleGroup.alpha = 0f;
                transitionDayTitleGroup.gameObject.SetActive(false);
            }

            float holdDuration = Mathf.Max(0f, holdSeconds);
            if (holdDuration > 0.001f)
            {
                float elapsed = 0f;
                while (elapsed < holdDuration)
                {
                    elapsed += Time.unscaledDeltaTime;
                    yield return null;
                }
            }

            if (startedWarmup)
            {
                while (StoreStartupLoadingWarmup.IsWarmingUp)
                {
                    yield return null;
                }
            }

            // 4. 검은 화면 페이드 아웃 (다음 화면/엔딩 밝아짐)
            float fadeInDuration = Mathf.Max(0f, fadeInSeconds);
            if (fadeInDuration > 0.001f)
            {
                float elapsed = 0f;
                while (elapsed < fadeInDuration)
                {
                    elapsed += Time.unscaledDeltaTime;
                    float t = Mathf.Clamp01(elapsed / fadeInDuration);
                    float alpha = Mathf.SmoothStep(1f, 0f, t);
                    fadeGroup.alpha = alpha;
                    UpdateCameraBlackoutCurtain(alpha);
                    yield return null;
                }
            }

            fadeGroup.alpha = 0f;
            fadeGroup.blocksRaycasts = false;
            fadeGroup.gameObject.SetActive(false);
            UpdateCameraBlackoutCurtain(0f);
            isTransitionFading = false;
            isDayBannerAudioHold = false;
            activeFadeCoroutine = null;
            ReleaseTransitionLock();
            SyncTimeSystemPauseState();

            // 5. 화면이 완전히 밝아진 뒤 약간의 여운을 두고 인게임 BGM을 크레센도(점점 커지게)로 재생
            if (hasDayBanner && activeAudioPlayer != null)
            {
                StoreBgmTrack targetTrack = ResolveTargetBgmForCurrentState();
                if (activeAudioPlayer is StoreAudioManager manager)
                {
                    manager.PlayBgmWithFadeIn(targetTrack, dayBgmCrescendoSeconds, dayBgmStartDelaySeconds);
                }
                else
                {
                    activeAudioPlayer.PlayBgm(targetTrack);
                }
            }
        }

        private CanvasGroup EnsureTransitionFadeOverlay()
        {
            if (transitionFadeOverlay != null && transitionDayTitleGroup != null && transitionDayTitleText != null)
            {
                return transitionFadeOverlay;
            }

            Transform existing = transform.Find("TransitionFadeOverlay");
            GameObject overlayObj;
            if (existing != null)
            {
                overlayObj = existing.gameObject;
            }
            else
            {
                overlayObj = new GameObject("TransitionFadeOverlay", typeof(RectTransform), typeof(Image), typeof(CanvasGroup), typeof(Canvas), typeof(GraphicRaycaster));
                overlayObj.transform.SetParent(transform, false);
            }

            // CanvasScaler 서브픽셀 반올림으로 상단/가장자리 1px 틈이 생기지 않도록
            // 대칭 오버스캔(-128/+128)과 최상위 sortingOrder(32000)로 화면 전체를 빈틈없이 암전
            RectTransform rt = overlayObj.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = new Vector2(-128f, -128f);
            rt.offsetMax = new Vector2(128f, 128f);
            rt.localScale = Vector3.one;

            Image bg = overlayObj.GetComponent<Image>();
            if (bg == null)
            {
                bg = overlayObj.AddComponent<Image>();
            }
            bg.sprite = null;
            bg.color = Color.black;
            bg.raycastTarget = true;

            Canvas overlayCanvas = overlayObj.GetComponent<Canvas>();
            if (overlayCanvas == null)
            {
                overlayCanvas = overlayObj.AddComponent<Canvas>();
            }
            overlayCanvas.overrideSorting = true;
            overlayCanvas.sortingOrder = 32000;

            if (overlayObj.GetComponent<GraphicRaycaster>() == null)
            {
                overlayObj.AddComponent<GraphicRaycaster>();
            }

            transitionFadeOverlay = overlayObj.GetComponent<CanvasGroup>();
            if (transitionFadeOverlay == null)
            {
                transitionFadeOverlay = overlayObj.AddComponent<CanvasGroup>();
            }

            // 중앙 'N일차' 타이틀 텍스트 (2x 슈퍼샘플링으로 선명하게 표시)
            Transform titleTr = overlayObj.transform.Find("DayTitleContainer");
            GameObject titleObj;
            if (titleTr != null)
            {
                titleObj = titleTr.gameObject;
            }
            else
            {
                titleObj = new GameObject("DayTitleContainer", typeof(RectTransform), typeof(CanvasGroup), typeof(Text));
                titleObj.transform.SetParent(overlayObj.transform, false);
                RectTransform titleRt = titleObj.GetComponent<RectTransform>();
                titleRt.anchorMin = new Vector2(0.5f, 0.5f);
                titleRt.anchorMax = new Vector2(0.5f, 0.5f);
                titleRt.pivot = new Vector2(0.5f, 0.5f);
                titleRt.anchoredPosition = Vector2.zero;
                titleRt.sizeDelta = new Vector2(1800f, 360f);
                titleRt.localScale = new Vector3(0.5f, 0.5f, 1f);
            }

            transitionDayTitleGroup = titleObj.GetComponent<CanvasGroup>() ?? titleObj.AddComponent<CanvasGroup>();
            transitionDayTitleGroup.alpha = 0f;
            transitionDayTitleGroup.interactable = false;
            transitionDayTitleGroup.blocksRaycasts = false;

            transitionDayTitleText = titleObj.GetComponent<Text>() ?? titleObj.AddComponent<Text>();
            transitionDayTitleText.font = ResolveTransitionTitleFont();
            transitionDayTitleText.fontSize = 160;
            transitionDayTitleText.fontStyle = FontStyle.Normal;
            transitionDayTitleText.color = new Color(0.98f, 0.98f, 0.96f, 1f);
            transitionDayTitleText.alignment = TextAnchor.MiddleCenter;
            transitionDayTitleText.horizontalOverflow = HorizontalWrapMode.Overflow;
            transitionDayTitleText.verticalOverflow = VerticalWrapMode.Overflow;
            transitionDayTitleText.raycastTarget = false;
            transitionDayTitleText.text = string.Empty;
            titleObj.SetActive(false);

            transitionFadeOverlay.alpha = 0f;
            transitionFadeOverlay.interactable = false;
            transitionFadeOverlay.blocksRaycasts = false;
            overlayObj.SetActive(false);
            return transitionFadeOverlay;
        }

        private FirstLaunchOnboardingController EnsureOnboardingController()
        {
            if (onboardingController == null)
            {
                onboardingController = GetComponent<FirstLaunchOnboardingController>();
                if (onboardingController == null)
                {
                    onboardingController = gameObject.AddComponent<FirstLaunchOnboardingController>();
                }
            }

            return onboardingController;
        }

        internal Font ResolveTransitionTitleFont()
        {
            if (lobbyPanel != null)
            {
                Transform titleTr = lobbyPanel.transform.Find("TitleGroup/TitleText");
                Text lobbyTitle = titleTr != null ? titleTr.GetComponent<Text>() : null;
                if (lobbyTitle != null && lobbyTitle.font != null)
                {
                    return lobbyTitle.font;
                }
            }

            Text anyText = GetComponentInChildren<Text>(true);
            if (anyText != null && anyText.font != null)
            {
                return anyText.font;
            }

            return Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }

        private void CancelActiveFadeTransition()
        {
            if (activeFadeCoroutine != null)
            {
                StopCoroutine(activeFadeCoroutine);
                activeFadeCoroutine = null;
            }

            isTransitionFading = false;
            isDayBannerAudioHold = false;
            isSettlementFadePending = false;
            isEndingFadePending = false;
            ReleaseTransitionLock();
            if (transitionDayTitleGroup != null)
            {
                transitionDayTitleGroup.alpha = 0f;
                transitionDayTitleGroup.gameObject.SetActive(false);
            }
            if (transitionFadeOverlay != null)
            {
                transitionFadeOverlay.alpha = 0f;
                transitionFadeOverlay.blocksRaycasts = false;
                transitionFadeOverlay.gameObject.SetActive(false);
            }
            UpdateCameraBlackoutCurtain(0f);
            SyncTimeSystemPauseState();
        }

        /// <summary>
        /// Unity 6 DX11 에디터 Game 뷰(16:9 Aspect + Windows DPI 배율)에서 ScreenSpaceOverlay Canvas가
        /// 3D 카메라 렌더 타깃보다 상단 1px 적게 클리핑되어 3D 화면이 1줄 비치는 현상을 완전히 없애기 위해
        /// 활성 3D 카메라 렌즈 바로 앞을 덮는 순수 검정 Unlit 커튼 쿼드를 페이드 알파와 동기화한다.
        /// </summary>
        private void UpdateCameraBlackoutCurtain(float alpha)
        {
            float clamped = Mathf.Clamp01(alpha);
            if (clamped <= 0.001f)
            {
                if (cameraBlackoutQuad != null)
                {
                    if (cameraBlackoutQuad.transform.parent != transform)
                    {
                        cameraBlackoutQuad.transform.SetParent(transform, false);
                    }
                    if (cameraBlackoutQuad.activeSelf)
                    {
                        cameraBlackoutQuad.SetActive(false);
                    }
                }
                return;
            }

            Camera cam = ResolveActiveRenderCamera();
            if (cam == null)
            {
                if (cameraBlackoutQuad != null && cameraBlackoutQuad.activeSelf)
                {
                    cameraBlackoutQuad.SetActive(false);
                }
                return;
            }

            if (cameraBlackoutQuad == null)
            {
                cameraBlackoutQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
                cameraBlackoutQuad.name = "TransitionCameraBlackoutQuad";
                Collider col = cameraBlackoutQuad.GetComponent<Collider>();
                if (col != null)
                {
                    Destroy(col);
                }

                MeshRenderer mr = cameraBlackoutQuad.GetComponent<MeshRenderer>();
                if (mr != null)
                {
                    mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                    mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
                    mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
                    mr.allowOcclusionWhenDynamic = false;

                    Shader shader = Shader.Find("Universal Render Pipeline/Unlit")
                        ?? Shader.Find("Sprites/Default")
                        ?? Shader.Find("Unlit/Color");
                    if (shader != null)
                    {
                        cameraBlackoutMaterial = new Material(shader)
                        {
                            name = "Mat_CameraTransitionBlackout"
                        };
                        cameraBlackoutMaterial.SetFloat("_Surface", 1f);
                        cameraBlackoutMaterial.SetFloat("_Blend", 0f);
                        cameraBlackoutMaterial.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                        cameraBlackoutMaterial.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                        cameraBlackoutMaterial.SetFloat("_ZWrite", 0f);
                        cameraBlackoutMaterial.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
                        cameraBlackoutMaterial.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                        cameraBlackoutMaterial.renderQueue = 4999;
                        mr.sharedMaterial = cameraBlackoutMaterial;
                    }
                }
            }

            int layer = 0;
            if ((cam.cullingMask & (1 << 0)) == 0)
            {
                for (int bit = 0; bit < 32; bit++)
                {
                    if ((cam.cullingMask & (1 << bit)) != 0)
                    {
                        layer = bit;
                        break;
                    }
                }
            }
            if (cameraBlackoutQuad.layer != layer)
            {
                cameraBlackoutQuad.layer = layer;
            }

            if (cameraBlackoutQuad.transform.parent != cam.transform)
            {
                cameraBlackoutQuad.transform.SetParent(cam.transform, false);
            }

            float dist = Mathf.Max(0.05f, cam.nearClipPlane + 0.04f);
            float height = cam.orthographic
                ? cam.orthographicSize * 2f * 3f
                : 2f * dist * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * 3f;
            float width = height * Mathf.Max(1f, cam.aspect) * 3f;

            cameraBlackoutQuad.transform.localPosition = new Vector3(0f, 0f, dist);
            cameraBlackoutQuad.transform.localRotation = Quaternion.identity;
            cameraBlackoutQuad.transform.localScale = new Vector3(width, height, 1f);

            if (cameraBlackoutMaterial != null)
            {
                Color c = new Color(0f, 0f, 0f, clamped);
                if (cameraBlackoutMaterial.HasProperty("_BaseColor"))
                {
                    cameraBlackoutMaterial.SetColor("_BaseColor", c);
                }
                if (cameraBlackoutMaterial.HasProperty("_Color"))
                {
                    cameraBlackoutMaterial.SetColor("_Color", c);
                }
            }

            if (!cameraBlackoutQuad.activeSelf)
            {
                cameraBlackoutQuad.SetActive(true);
            }
        }

        private static Camera ResolveActiveRenderCamera()
        {
            Camera best = null;
            Camera[] cams = Camera.allCameras;
            for (int i = 0; i < cams.Length; i++)
            {
                Camera c = cams[i];
                if (c == null || !c.isActiveAndEnabled || c.targetTexture != null) continue;
                if (best == null || c.depth >= best.depth)
                {
                    best = c;
                }
            }
            if (best != null)
            {
                return best;
            }

            Camera mainCam = Camera.main;
            if (mainCam != null && mainCam.isActiveAndEnabled && mainCam.targetTexture == null)
            {
                return mainCam;
            }

            return null;
        }

        private void DestroyCameraBlackoutCurtain()
        {
            if (cameraBlackoutQuad != null)
            {
                Destroy(cameraBlackoutQuad);
                cameraBlackoutQuad = null;
            }
            if (cameraBlackoutMaterial != null)
            {
                Destroy(cameraBlackoutMaterial);
                cameraBlackoutMaterial = null;
            }
        }

        public void ShowEmployeeSettlementScreen()
        {
            StopEndingCinematic();
            CloseSettingsPanel();
            ClosePauseMenu();
            CloseCommandOverlay();
            RestoreTimeScale();

            CurrentMode = UiScreenMode.Settlement;
            isWaitingSettlementReceiptPrint = false;

            if (lobbyPanel != null) lobbyPanel.SetVisible(false);
            if (personaSetupPanel != null) personaSetupPanel.SetVisible(false);
            if (inGameHud != null) inGameHud.SetVisible(false);
            if (settlementPanel != null) settlementPanel.SetVisible(false);
            if (endingPanel != null) endingPanel.SetVisible(false);

            EmployeeSettlementPanelPresenter empPanel = EnsureEmployeeSettlementPanel();
            if (empPanel != null)
            {
                empPanel.SetVisible(true);
                empPanel.RenderEmployeeSettlement(
                    lastSettlementResult,
                    CurrentPersona,
                    lastEmployeeSnapshot,
                    ResolveTransitionTitleFont(),
                    ResolveClipboardSprite());
            }

            activeAudioPlayer?.PlaySfx(StoreSfxId.PaperFlip);
            SyncBgmForCurrentState();
            AcquireScreenLock("EmployeeSettlementScreen");
        }

        private EmployeeSettlementPanelPresenter EnsureEmployeeSettlementPanel()
        {
            if (employeeSettlementPanel != null)
            {
                employeeSettlementPanel.BindAudioPlayer(activeAudioPlayer);
                employeeSettlementPanel.WageSettlementConfirmed -= HandleEmployeeWageSettlementConfirmed;
                employeeSettlementPanel.WageSettlementConfirmed += HandleEmployeeWageSettlementConfirmed;
                return employeeSettlementPanel;
            }

            Transform existing = transform.Find("EmployeeSettlementPanel");
            if (existing != null)
            {
                employeeSettlementPanel = existing.GetComponent<EmployeeSettlementPanelPresenter>();
            }

            if (employeeSettlementPanel == null)
            {
                GameObject panelObj = new GameObject("EmployeeSettlementPanel", typeof(RectTransform), typeof(Image));
                panelObj.transform.SetParent(transform, false);
                if (endingPanel != null)
                {
                    panelObj.transform.SetSiblingIndex(endingPanel.transform.GetSiblingIndex());
                }
                employeeSettlementPanel = panelObj.AddComponent<EmployeeSettlementPanelPresenter>();
            }

            employeeSettlementPanel.EnsureRuntimeUiBuilt(ResolveTransitionTitleFont(), ResolveClipboardSprite());
            employeeSettlementPanel.BindAudioPlayer(activeAudioPlayer);
            employeeSettlementPanel.WageSettlementConfirmed -= HandleEmployeeWageSettlementConfirmed;
            employeeSettlementPanel.WageSettlementConfirmed += HandleEmployeeWageSettlementConfirmed;
            return employeeSettlementPanel;
        }

        private Sprite ResolveClipboardSprite()
        {
            if (personaSetupPanel != null)
            {
                Transform clipTr = personaSetupPanel.transform.Find("ResumeClipboard");
                Image clipImg = clipTr != null ? clipTr.GetComponent<Image>() : null;
                if (clipImg != null && clipImg.sprite != null)
                {
                    return clipImg.sprite;
                }
            }

            return null;
        }

        private void HandleNextDayClicked()
        {
            if (isTransitionFading) return;
            ShowEmployeeSettlementScreen();
        }

        private void HandleEmployeeWageSettlementConfirmed(
            WageAdjustmentOption option,
            EmployeePersonaSetupData updatedPersona)
        {
            if (isTransitionFading) return;

            int nextDay = Mathf.Max(2, lastSettlementResult.DayNumber + 1);
            int paidDailyWageWon = EmployeePersonaPresets.ComputeDailyOperatingCostWon(updatedPersona.HourlyWageWon);
            // 당일 종료 보유 재화에서 정산된 알바 일급을 차감해 다음 날로 이월 (마이너스 적자 이월 허용)
            int carryBalance = lastSettlementResult.FinalBalanceWon - paidDailyWageWon;

            StartFadeTransition(() =>
            {
                if (employeeSettlementPanel != null)
                {
                    employeeSettlementPanel.SetVisible(false);
                }

                CurrentPersona = updatedPersona;
                if (settlementSession == null)
                {
                    settlementSession = new DaySettlementSession(settlementSettings);
                }
                settlementSession.SetUseActualItemSalesOnly(useActualItemSalesOnly);
                settlementSession.SetFixedOperatingCostWon(0);

                EmotionStatRates demoRates = EmotionStatRates.CreateDemoDefault();
                lastEmployeeSnapshot = new EmployeeHudSnapshot(
                    updatedPersona.EmployeeName,
                    updatedPersona.PersonalityTraits,
                    StaffWorkRole.Idle,
                    "IDLE",
                    StaffMoveBadge.Idle,
                    updatedPersona.Profile.InitialStress,
                    demoRates.InitialFatigue,
                    updatedPersona.Profile.Loyalty);

                PersonaConfirmed?.Invoke(updatedPersona);
                StartDayInternal(nextDay, carryBalance, settlementSettings.DayDurationSeconds, playDoorChime: true);
            }, dayBannerText: $"{nextDay}일차");
        }

        private void HandleRetryDayClicked()
        {
            if (isTransitionFading) return;

            if (gameOverDay > 0)
            {
                HandleGameOverRetry(GameOverRetryChoice.CurrentDay);
                return;
            }

            StartFadeTransition(() =>
            {
                StartDayInternal(1, settlementSettings.StartingBalanceWon, settlementSettings.DayDurationSeconds, playDoorChime: true);
            }, dayBannerText: "1일차");
        }

        private void HandleGameOverRetry(GameOverRetryChoice choice)
        {
            if (isTransitionFading || gameOverDay <= 0 || !IsEndingVisible) return;

            if (choice == GameOverRetryChoice.FromBeginning)
            {
                lastSettlementResult = default;
                ShowLobby();
                ShowPersonaSetup();
                return;
            }

            int day = choice == GameOverRetryChoice.PreviousDay ? gameOverDay - 1 : gameOverDay;
            if (!dayStartCheckpoints.TryGetValue(day, out DayStartCheckpoint checkpoint)) return;

            StartFadeTransition(() => ReplayDay(day, checkpoint), dayBannerText: $"{day}일차");
        }

        private void ReplayDay(int day, DayStartCheckpoint checkpoint)
        {
            StopEndingCinematic();
            foreach (int key in dayStartCheckpoints.Keys.Where(value => value > day).ToArray())
                dayStartCheckpoints.Remove(key);
            foreach (int key in dailyClosingStressByDay.Keys.Where(value => value >= day).ToArray())
                dailyClosingStressByDay.Remove(key);
            foreach (int key in reputationSnapshotsByDay.Keys.Where(value => value > day).ToArray())
                reputationSnapshotsByDay.Remove(key);

            latestReputationSnapshot = reputationSnapshotsByDay.TryGetValue(day, out StoreReputationDaySnapshot reputation)
                ? reputation
                : StoreReputationDaySnapshot.CreateDefault();
            lastSettlementResult = default;
            CurrentPersona = checkpoint.Persona;
            lastEmployeeSnapshot = checkpoint.Employee;

            IsReplayingDay = true;
            try
            {
                PersonaConfirmed?.Invoke(CurrentPersona);
                StartDayInternal(day, checkpoint.BalanceWon, checkpoint.DurationSeconds,
                    playDoorChime: true, inventoryCheckpoint: checkpoint.Inventory);
            }
            finally
            {
                IsReplayingDay = false;
            }
        }

        private void HandleLobbyQuitClicked()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private void HandleOverlayCommandSubmitted(string commandText)
        {
            inGameHud?.AppendChatLog("사장", commandText, ChatLogSenderKind.Player);
            CloseCommandOverlay();
            TextCommandSubmitted?.Invoke(commandText);
        }

        private void HandleOverlayCancelClicked()
        {
            CloseCommandOverlay();
            CancelWorkRequested?.Invoke();
        }
    }

    /// <summary>
    /// 화면 UI는 Canvas 배율에 맞춰 글자를 그리고, 월드 UI는 근거리에서도 읽을 수 있도록 아틀라스 해상도를 높인다.
    /// </summary>
    internal static class UiCrispTypographyUtility
    {
        private static readonly System.Collections.Generic.HashSet<Text> ProcessedTexts =
            new System.Collections.Generic.HashSet<Text>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCache()
        {
            ProcessedTexts.Clear();
        }

        public static void EnableScreenPixelAlignment(Canvas canvas)
        {
            if (canvas == null || canvas.rootCanvas.renderMode == RenderMode.WorldSpace) return;
            canvas.rootCanvas.pixelPerfect = true;
            if (canvas.overridePixelPerfect)
                canvas.pixelPerfect = true;
        }

        public static void ApplyPaperNoteTypography(RectTransform content, Font font)
        {
            Vector3 scale = content.localScale;
            float layoutScale = scale.x > 0f && scale.x < 1f && Mathf.Approximately(scale.x, scale.y)
                ? scale.x
                : 1f;

            if (layoutScale < 1f)
            {
                // Bake the authored note scale into its layout so screen text is rasterized at its displayed size.
                content.localScale = new Vector3(1f, 1f, scale.z);
                content.sizeDelta *= layoutScale;
                foreach (RectTransform child in content.GetComponentsInChildren<RectTransform>(true))
                {
                    if (child == content) continue;
                    child.sizeDelta *= layoutScale;
                    child.anchoredPosition *= layoutScale;
                }
            }

            EnableScreenPixelAlignment(content.GetComponentInParent<Canvas>(true));
            foreach (Text text in content.GetComponentsInChildren<Text>(true))
            {
                if (font != null) text.font = font;
                text.fontSize = Mathf.Max(18, Mathf.RoundToInt(text.fontSize * layoutScale));
                if (text.color.grayscale < 0.5f)
                    text.color = new Color(0.09f, 0.08f, 0.07f, text.color.a);
            }
        }

        public static void ApplyToHierarchy(GameObject root)
        {
            if (root == null || !root.activeInHierarchy)
            {
                return;
            }

            Canvas canvas = root.GetComponentInParent<Canvas>();
            Canvas rootCanvas = canvas != null ? canvas.rootCanvas : null;
            bool isWorldSpaceCanvas = rootCanvas != null && rootCanvas.renderMode == RenderMode.WorldSpace;
            if (isWorldSpaceCanvas)
            {
                Canvas.ForceUpdateCanvases();
                CanvasScaler worldScaler = rootCanvas.GetComponent<CanvasScaler>();
                if (worldScaler != null && worldScaler.dynamicPixelsPerUnit < 3f)
                {
                    worldScaler.dynamicPixelsPerUnit = 3f;
                }
            }

            float canvasScaleX = rootCanvas != null && Mathf.Abs(rootCanvas.transform.lossyScale.x) > 0.0001f
                ? Mathf.Abs(rootCanvas.transform.lossyScale.x)
                : 1f;
            EnableScreenPixelAlignment(canvas);

            Text[] texts = root.GetComponentsInChildren<Text>(includeInactive: false);
            for (int i = 0; i < texts.Length; i++)
            {
                Text txt = texts[i];
                if (txt == null)
                {
                    continue;
                }

                if (txt.fontStyle == FontStyle.Bold)
                {
                    txt.fontStyle = FontStyle.Normal;
                }
                else if (txt.fontStyle == FontStyle.BoldAndItalic)
                {
                    txt.fontStyle = FontStyle.Italic;
                }

                Shadow[] shadows = txt.GetComponents<Shadow>();
                for (int s = 0; s < shadows.Length; s++)
                {
                    Shadow shadow = shadows[s];
                    if (shadow != null && !(shadow is Outline))
                    {
                        shadow.enabled = false;
                    }
                }

                // Screen-space Text already rasterizes dynamic fonts using Canvas.scaleFactor.
                // Pixel alignment preserves stretch anchors and avoids filtering a scaled-down glyph bitmap.
                if (!isWorldSpaceCanvas)
                {
                    EnableScreenPixelAlignment(txt.canvas);
                    continue;
                }

                if (!ProcessedTexts.Add(txt))
                {
                    continue;
                }

                if (txt.GetComponentInParent<InputField>() != null ||
                    txt.GetComponent<ContentSizeFitter>() != null ||
                    (txt.transform.parent != null && txt.transform.parent.GetComponent<LayoutGroup>() != null) ||
                    txt.resizeTextForBestFit)
                {
                    continue;
                }

                RectTransform rt = txt.rectTransform;
                if (rt == null ||
                    rt.localScale.x < 0.75f ||
                    (Mathf.Abs(rt.lossyScale.x) / canvasScaleX) < 0.75f)
                {
                    continue;
                }

                Rect currentRect = rt.rect;
                if (currentRect.width < 4f || currentRect.height < 4f)
                {
                    continue;
                }

                float factor = txt.fontSize >= 56 ? 1.5f : 2.0f;
                int targetFontSize = Mathf.Clamp(Mathf.RoundToInt(txt.fontSize * factor), 24, 140);
                float actualFactor = txt.fontSize > 0 ? (float)targetFontSize / txt.fontSize : factor;
                if (actualFactor <= 1.01f)
                {
                    continue;
                }

                if (Vector2.Distance(rt.anchorMin, rt.anchorMax) <= 0.001f)
                {
                    rt.sizeDelta = new Vector2(rt.sizeDelta.x * actualFactor, rt.sizeDelta.y * actualFactor);
                    rt.localScale = new Vector3(
                        rt.localScale.x / actualFactor,
                        rt.localScale.y / actualFactor,
                        rt.localScale.z);
                }
                else
                {
                    Vector3 worldCenter = rt.TransformPoint(currentRect.center);
                    rt.anchorMin = new Vector2(0.5f, 0.5f);
                    rt.anchorMax = new Vector2(0.5f, 0.5f);
                    rt.pivot = new Vector2(0.5f, 0.5f);
                    rt.sizeDelta = new Vector2(currentRect.width * actualFactor, currentRect.height * actualFactor);
                    rt.localScale = new Vector3(
                        rt.localScale.x / actualFactor,
                        rt.localScale.y / actualFactor,
                        rt.localScale.z);
                    rt.position = worldCenter;
                }

                txt.fontSize = targetFontSize;

                Outline[] outlines = txt.GetComponents<Outline>();
                for (int o = 0; o < outlines.Length; o++)
                {
                    Outline outline = outlines[o];
                    if (outline != null && outline.enabled)
                    {
                        outline.effectDistance *= actualFactor * 0.70f;
                    }
                }
            }
        }
    }

    /// <summary>
    /// 일차별 매뉴얼 및 UI에서 전날 손님 평가·현재 매장 평판·오늘 손님 유입 변화를 표시하기 위한 스냅샷.
    /// </summary>
    public readonly struct StoreReputationDaySnapshot
    {
        public readonly bool HasPreviousDayEvaluation;
        public readonly int EvaluatedPreviousDay;
        public readonly float PreviousDayScore;
        public readonly int PreviousReviewCount;
        public readonly int PreviousGroupReviewCount;
        public readonly int PreviousEventPenaltyCount;
        public readonly float PreviousEventPenaltyTotal;
        public readonly string PreviousMainIssue;
        public readonly float CurrentReputation;
        public readonly float ArrivalIntervalFactor;

        public StoreReputationDaySnapshot(
            bool hasPreviousDayEvaluation,
            int evaluatedPreviousDay,
            float previousDayScore,
            int previousReviewCount,
            int previousGroupReviewCount,
            int previousEventPenaltyCount,
            float previousEventPenaltyTotal,
            string previousMainIssue,
            float currentReputation,
            float arrivalIntervalFactor)
        {
            HasPreviousDayEvaluation = hasPreviousDayEvaluation;
            EvaluatedPreviousDay = evaluatedPreviousDay;
            PreviousDayScore = previousDayScore;
            PreviousReviewCount = Mathf.Max(0, previousReviewCount);
            PreviousGroupReviewCount = Mathf.Max(0, previousGroupReviewCount);
            PreviousEventPenaltyCount = Mathf.Max(0, previousEventPenaltyCount);
            PreviousEventPenaltyTotal = Mathf.Max(0f, previousEventPenaltyTotal);
            PreviousMainIssue = string.IsNullOrWhiteSpace(previousMainIssue) ? "없음" : previousMainIssue.Trim();
            CurrentReputation = Mathf.Clamp(currentReputation, 0f, 100f);
            ArrivalIntervalFactor = arrivalIntervalFactor > 0f ? arrivalIntervalFactor : 1f;
        }

        public static StoreReputationDaySnapshot CreateDefault()
        {
            return new StoreReputationDaySnapshot(
                hasPreviousDayEvaluation: false,
                evaluatedPreviousDay: 0,
                previousDayScore: 0f,
                previousReviewCount: 0,
                previousGroupReviewCount: 0,
                previousEventPenaltyCount: 0,
                previousEventPenaltyTotal: 0f,
                previousMainIssue: "없음",
                currentReputation: 70f,
                arrivalIntervalFactor: 1f);
        }

        public string TrafficLabel => ArrivalIntervalFactor < 1f
            ? "증가"
            : ArrivalIntervalFactor > 1f ? "감소" : "보통";
    }
}
