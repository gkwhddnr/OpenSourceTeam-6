using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Stopwatch = System.Diagnostics.Stopwatch;
using OpenSourceTeam6.Customers.Unity;
using OpenSourceTeam6.Movement.Core;
using OpenSourceTeam6.Movement.Unity;
using OpenSourceTeam6.Time.Unity;
using OpenSourceTeam6.UI.Core;
using OpenSourceTeam6.UI.Unity;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using Whisper;
using Whisper.Utils;

namespace EmployeeVoice
{
    // Bridges the existing public movement and UI contracts without changing their owners' assets.
    public sealed class VoiceMovementIntegration : MonoBehaviour
    {
        private enum DiningBinWork { None, Walking, Cleaning }

        [SerializeField] private GameObject uiPrefab = null;
        [Tooltip("Use the scene's existing team UI instead of creating a second UI instance.")]
        [SerializeField] private StoreUiSessionController existingUi = null;
        [SerializeField] private BusinessTimeController businessTime = null;
        [SerializeField] private EmployeeMovementController employee = null;
        [SerializeField, Min(0.1f)] private float angerReactionSeconds = 2f;
        [SerializeField] private Collider angerStrikeSurface;
        [SerializeField] private Transform employeeStatusAnchor = null;
        [SerializeField] private Transform restockDestination = null;
        [SerializeField] private Transform restockSnackDestination = null;
        [SerializeField] private Transform restockRamenDestination = null;
        [SerializeField] private Transform restockDailyGoodsDestination = null;
        [SerializeField] private Transform restockIceCreamDestination = null;
        [SerializeField] private Transform restockWalkInDestination = null;
        [SerializeField] private Transform restockHotFoodDestination = null;
        [SerializeField] private Transform cleanDestination = null;
        [SerializeField] private Transform restDestination = null;
        [SerializeField] private NpcDiningWasteBin diningWasteBin;
        [SerializeField] private Transform paymentDestination = null;
        [SerializeField] private Transform cashierDestination = null;
        [Tooltip("Employee AI gateway URL. Local development uses 127.0.0.1. Remote deployments require HTTPS.")]
        [SerializeField] private string gatewayBaseUrl = GatewayEmployeeAiService.DefaultBaseUrl;
        [SerializeField] private string whisperModelPath = "Assets/_Project/LeeSeungJae/Assets/ggml-large-v3-turbo-q5_0.bin";
        [Tooltip("Optional Vulkan GPU inference trial. Unsupported devices may fall back to CPU.")]
        [SerializeField] private bool enableWhisperGpu = true;
        [SerializeField] private WhisperManager whisperGpuPrefab = null;
        [Tooltip("Optional exact microphone device name. Empty uses the system default.")]
        [SerializeField] private string microphoneDeviceName = "";
        [Tooltip("Boost quiet microphone recordings before transcription.")]
        [SerializeField] private bool boostQuietInput = true;
        [InspectorName("음성 지시 재질문 확률 (%)")]
        [Tooltip("말을 알아듣기 어려운 특이사항이 있는 직원에게만 적용합니다. 재질문 직후에는 한 번 건너뜁니다.")]
        [SerializeField, Range(0, 100)] private int voiceRepeatChancePercent = 30;
        private bool awaitingVoiceRetry;
        [Tooltip("Log transcripts and employee lines to the Console and enable in-memory comparisons (F10/F11).")]
        [SerializeField] private bool enableVoiceDiagnostics = false;
        [Tooltip("Use store vocabulary as Whisper context. Compare with F11.")]
        [SerializeField] private bool useWhisperVocabulary = true;
        [Tooltip("Vocabulary supplied as context, not a command or guaranteed transcription.")]
        [SerializeField, TextArea] private string whisperVocabulary = "진열, 재고, 과자, 스낵, 라면, 생필품, 아이스크림, 냉장고, 워크인, 핫바, 청소, 계산대, 캐셔";
        [Tooltip("Scale each conversational insult or urgent utterance, including repeats.")]
        [SerializeField, Min(0f)] private float conversationStressIncreaseScale = 1f;
        [Tooltip("Scale stress recovery for each conversational praise or apology.")]
        [SerializeField, Min(0f)] private float conversationStressRecoveryScale = 1f;
        [SerializeField] private EmployeePersonality personality = new EmployeePersonality { employeeName = "민수" };

        private StoreUiSessionController ui;
        private IAgentMovement movement;
        private NpcEmployeeAnimation employeeAnimation;
        private bool walkingFallSuspended;
        private float angerTimeRemaining;
        private float angerDuration;
        private int nextAngerGesture;
        private AngerGesture angerGesture;
        private Vector3 angerStrikeTarget;
        private MicrophoneRecord microphone;
        private WhisperManager whisper;
        private IEmployeeAiService aiService;
        private CancellationTokenSource decisionCancellation;
        private CancellationTokenSource dialogueCancellation;
        private readonly System.Random random = new System.Random();
        private bool processing;
        private bool recording;
        private bool subscribed;
        private bool isQuitting;
        private bool transcriptionInFlight;
        private bool inferenceInFlight;
        private long activeMove;
        private int generation;
        private string transcript = "";
        private float recordingStartedAt;
        private const float MaxRecordingSeconds = 55f;
        private StaffMoveBadge badge = StaffMoveBadge.Idle;
        private string currentAction = "IDLE";
        private float[] diagnosticAudio;
        private int diagnosticFrequency;
        private int diagnosticChannels;
        private PlayerRigController playerRig;
        private Vector3? selectedDestination;
        private Vector3? recordedDestination;
        private bool cursorWasLocked;
        private bool activeMoveIsRestock;
        private DiningBinWork diningBinWork;
        private StaffWorkRole activeWorkRole = StaffWorkRole.Idle;
        private EmployeeAction activeMoveAction = EmployeeAction.ACCEPT_NORMAL;
        private string activeRestockTarget;
        private NpcStockPlacement? activeRestockPlacement;
        private string activeWork = null;
        private long lastArrivedMove;
        private bool isEmployeeResting;
        private Vector3 employeeHomeRestPosition;
        private bool hasEmployeeHomeRestPosition;
        private bool activeMoveIsRest;
        private const float EmployeeFloorCleanDurationSeconds = 2.6f;
        private bool activeMoveIsClean;
        private int activeCleanSpillId = -1;
        private int pendingCleanFinishSpillId = -1;
        private bool autoContinueCleaning;
        private bool pendingContinueCleanAfterEvent;
        private int lastCompletedCleanSpillId = -1;
        private int consecutiveCleanSpotsDone;
        private const int MaxConsecutiveCleanSpotsPerCommand = 24;
        private float cleanAnimationRemaining;
        private float cleanAnimationTotalDuration = EmployeeFloorCleanDurationSeconds;
        private GameObject employeePhoneProp;
        private float employeePhonePropRemaining;
        private Material employeePhoneBodyMat;
        private Material employeePhoneScreenMat;
        private EmployeePersonalityProfile currentProfile = EmployeePersonalityProfile.CreatePreset1Diligent();
        private float stressFloat = 20f;
        private float fatigueFloat = 10f;
        private float workFatigueMultiplier = 1f;
        private PersonaEvaluationResult stagedPersonaEvaluation;
        private string appliedPersonaRequestId;
        private PersonaEvaluationClient personaEvaluationClient;

        // Integration point for the hiring UI. The owner must call on the Unity
        // thread and verify its current inputs again before confirming the hire.
        public Task<PersonaEvaluationResult> EvaluatePersonaAsync(string employeeName, string traits,
            CancellationToken cancellation = default)
        {
            if (personaEvaluationClient == null) personaEvaluationClient = new PersonaEvaluationClient(gatewayBaseUrl);
            stagedPersonaEvaluation = null;
            return personaEvaluationClient.EvaluateAsync(employeeName, traits, cancellation);
        }

        public bool IsPersonaEvaluationPending => personaEvaluationClient != null && personaEvaluationClient.IsPending;

        /// <summary>
        /// 엔딩 도달 시 입력된 알바생 성격과 최종 스트레스를 바탕으로 AI의 마지막 반응 한마디를 생성한다.
        /// Gateway 미연결/오프라인 환경에서는 null을 반환해 호출 측 폴백 대사를 사용하도록 한다.
        /// </summary>
        public async Task<string> RequestEndingReactionDialogueAsync(
            StoreEndingType endingType,
            EmployeePersonaSetupData persona,
            float endingStress,
            CancellationToken cancellation = default)
        {
            if (aiService == null)
            {
                aiService = new GatewayEmployeeAiService(gatewayBaseUrl);
            }

            EmployeePersonality tempPersona = personality != null
                ? personality
                : new EmployeePersonality();

            string safeTraits = string.IsNullOrWhiteSpace(persona.PersonalityTraits)
                ? (string.IsNullOrWhiteSpace(tempPersona.traits) ? "성실함" : tempPersona.traits)
                : persona.PersonalityTraits.Trim();
            int clampedStress = Mathf.Clamp(Mathf.RoundToInt(endingStress), 0, 100);
            int clampedFatigue = Mathf.Clamp(tempPersona.fatigue, 0, 100);
            int clampedLoyalty = Mathf.Clamp(Mathf.RoundToInt(persona.Profile.Loyalty), 0, 100);

            EmployeePersonality endingSnapshot = new EmployeePersonality
            {
                archetype = MapToVoiceArchetype(persona.Profile.Archetype),
                traits = safeTraits,
                stress = clampedStress,
                fatigue = clampedFatigue,
                loyalty = clampedLoyalty
            };

            string promptUtterance;
            string tone;
            switch (endingType)
            {
                case StoreEndingType.NormalEnding1_SuccessLowStress:
                    promptUtterance = "7일차까지 목표 매출을 완벽히 달성해서 우리 편의점이 대박 나고 둘 다 억만장자가 됐어! 그동안 정말 고생 많았어, 마지막 소감 한마디 해줘.";
                    tone = "PRAISE";
                    break;
                case StoreEndingType.BadEnding2_StressOverflow:
                    promptUtterance = "스트레스가 한계를 넘어 결국 편의점을 폭파시키고 떠나게 됐어. 폭발하는 가게를 뒤로하고 사장에게 남기는 마지막 한마디를 말해줘.";
                    tone = "INSULT";
                    break;
                case StoreEndingType.BadEnding3_Arsonist:
                    promptUtterance = "방화범을 제때 신고하지 못해서 편의점이 불길에 다 타버렸어. 불타는 가게를 바라보며 사장에게 마지막 한마디 해줘.";
                    tone = "URGENT";
                    break;
                default:
                    promptUtterance = "편의점 영업이 모두 끝났어. 사장에게 마지막 한마디 해줘.";
                    tone = "NEUTRAL";
                    break;
            }

            try
            {
                var decision = new EmployeeDecision("TALK", "NONE", tone, "NONE");
                var request = new EmployeeAiRequest(
                    Guid.NewGuid().ToString("D"),
                    promptUtterance,
                    endingSnapshot,
                    StaffWorkRole.Idle,
                    isMoving: false,
                    decision: decision);
                string response = await aiService.DialogueAsync(request, cancellation).ConfigureAwait(false);
                if (TryNormalizeDialogue(response, out string normalized))
                {
                    return normalized;
                }
            }
            catch (OperationCanceledException)
            {
                return null;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[VoiceIntegration] 엔딩 AI 한마디 생성 실패(폴백 사용): " + ex.Message);
            }

            return null;
        }

        public void CancelPersonaEvaluation()
        {
            personaEvaluationClient?.Cancel();
            stagedPersonaEvaluation = null;
        }

        // The hiring UI must call this before raising PersonaConfirmed, then pass
        // the returned data into its normal confirmation and settlement flow.
        public bool TryPrepareEvaluatedPersona(EmployeePersonaSetupData baseline, PersonaEvaluationResult evaluation,
            out EmployeePersonaSetupData prepared, out string reason)
        {
            prepared = baseline;
            if (evaluation == null || !evaluation.Matches(baseline.EmployeeName, baseline.PersonalityTraits))
            { reason = "이력서가 변경되어 다시 심사해야 합니다."; return false; }
            if (evaluation.RequestId == appliedPersonaRequestId)
            { reason = "이미 적용한 이력서 심사 결과입니다."; return false; }
            if (recording || processing || transcriptionInFlight || inferenceInFlight || activeMove != 0)
            { reason = "진행 중인 명령이나 이동이 끝난 뒤 직원을 변경해 주세요."; return false; }
            prepared = evaluation.BuildPersona(baseline);
            stagedPersonaEvaluation = evaluation;
            reason = "";
            return true;
        }

        public void ClearPendingPersonaEvaluation() => stagedPersonaEvaluation = null;

        // The hiring UI can provide a snapshot before starting a day; no UI ownership is assumed here.
        public bool TryApplyEmployeePersonality(EmployeePersonality selected, out string reason)
        {
            if (selected == null || string.IsNullOrWhiteSpace(selected.employeeName) ||
                selected.employeeName.Length > 12 || selected.employeeName.Any(char.IsControl))
            { reason = "직원 이름은 1~12자로 입력해 주세요."; return false; }
            if (string.IsNullOrWhiteSpace(selected.traits) || selected.traits.Length > 50 || selected.traits.Any(char.IsControl))
            { reason = "직원 성격은 1~50자로 입력해 주세요."; return false; }
            if (recording || processing || transcriptionInFlight || inferenceInFlight || activeMove != 0)
            { reason = "진행 중인 명령이나 이동이 끝난 뒤 직원을 변경해 주세요."; return false; }

            // Copy rather than sharing mutable UI-owned data with asynchronous inference.
            personality = new EmployeePersonality
            {
                employeeName = selected.employeeName.Trim(), traits = selected.traits ?? "", archetype = selected.archetype,
                diligence = Mathf.Clamp(selected.diligence, 0, 100),
                literalness = Mathf.Clamp(selected.literalness, 0, 100),
                laziness = Mathf.Clamp(selected.laziness, 0, 100),
                stress = Mathf.Clamp(selected.stress, 0, 100),
                fatigue = Mathf.Clamp(selected.fatigue, 0, 100),
                loyalty = Mathf.Clamp(selected.loyalty, 0, 100)
            };
            stressFloat = personality.stress;
            fatigueFloat = personality.fatigue;
            currentProfile = EmployeePersonaPresets.InferProfileFromTraits(personality.traits);
            workFatigueMultiplier = 1f;
            awaitingVoiceRetry = false;
            stagedPersonaEvaluation = null;
            reason = "";
            UpdateHud();
            return true;
        }

        private void OnPersonaConfirmed(EmployeePersonaSetupData setupData)
        {
            awaitingVoiceRetry = false;
            PersonaEvaluationResult evaluation = stagedPersonaEvaluation;
            stagedPersonaEvaluation = null;
            if (evaluation != null && evaluation.RequestId != appliedPersonaRequestId &&
                evaluation.Matches(setupData.EmployeeName, setupData.PersonalityTraits) &&
                evaluation.HourlyWageWon == setupData.HourlyWageWon)
            {
                setupData = evaluation.BuildPersona(setupData);
                workFatigueMultiplier = evaluation.WorkFatigueMultiplier;
                appliedPersonaRequestId = evaluation.RequestId;
            }
            else
            {
                workFatigueMultiplier = setupData.Profile.WorkFatigueMultiplier;
                if (evaluation != null) Debug.LogWarning("[VoiceIntegration] 이력서가 변경되어 심사 결과를 적용하지 않았습니다.");
            }
            currentProfile = setupData.Profile;
            EmotionStatRates demoRates = EmotionStatRates.CreateDemoDefault();
            stressFloat = currentProfile.InitialStress;
            fatigueFloat = demoRates.InitialFatigue;

            string sanitizedName = string.IsNullOrWhiteSpace(setupData.EmployeeName)
                ? EmployeePersonaPresets.Preset1Name
                : setupData.EmployeeName.Trim();

            personality = new EmployeePersonality
            {
                employeeName = sanitizedName,
                traits = setupData.PersonalityTraits ?? "",
                archetype = MapToVoiceArchetype(currentProfile.Archetype),
                diligence = Mathf.Clamp(Mathf.RoundToInt(currentProfile.Diligence), 0, 100),
                literalness = currentProfile.Archetype == PersonaArchetype.LiteralRigid ? 85 : 20,
                laziness = Mathf.Clamp(Mathf.RoundToInt(currentProfile.Laziness), 0, 100),
                stress = Mathf.Clamp(Mathf.RoundToInt(stressFloat), 0, 100),
                fatigue = Mathf.Clamp(Mathf.RoundToInt(fatigueFloat), 0, 100),
                loyalty = Mathf.Clamp(Mathf.RoundToInt(currentProfile.Loyalty), 0, 100)
            };

            UpdateHud();
        }

        private static EmployeeArchetype MapToVoiceArchetype(PersonaArchetype archetype)
        {
            switch (archetype)
            {
                case PersonaArchetype.LazyComplainer: return EmployeeArchetype.LazyComplainer;
                case PersonaArchetype.FragileTimid: return EmployeeArchetype.FragileTimid;
                case PersonaArchetype.LiteralRigid: return EmployeeArchetype.LiteralRigid;
                case PersonaArchetype.PassionateHasty: return EmployeeArchetype.PassionateHasty;
                default: return EmployeeArchetype.DiligentStandard;
            }
        }

        private void Start()
        {
            if ((existingUi == null && uiPrefab == null) || employee == null || restockDestination == null)
            {
                Debug.LogError("[VoiceIntegration] UI, employee or test destination is not assigned.", this);
                enabled = false;
                return;
            }
            if (FindAnyObjectByType<EventSystem>() == null)
            {
                var eventSystem = new GameObject("Voice Integration EventSystem");
                eventSystem.transform.SetParent(transform, false);
                eventSystem.AddComponent<EventSystem>();
                eventSystem.AddComponent<InputSystemUIInputModule>();
            }
            if (existingUi != null)
                ui = existingUi;
            else
            {
                GameObject uiInstance = Instantiate(uiPrefab);
                uiInstance.transform.SetParent(transform, false);
                uiInstance.transform.localScale = Vector3.one;
                ui = uiInstance.GetComponent<StoreUiSessionController>();
            }
            if (ui == null)
            {
                Debug.LogError("[VoiceIntegration] The UI prefab has no StoreUiSessionController.", this);
                enabled = false;
                return;
            }
            // A scene-owned team UI may already own a clock bridge on another object.
            if (existingUi == null && businessTime != null && businessTime.isActiveAndEnabled)
            {
                var timeBridge = ui.gameObject.GetComponent<UiBusinessTimeBridge>();
                if (timeBridge == null)
                {
                    timeBridge = ui.gameObject.AddComponent<UiBusinessTimeBridge>();
                    if (!timeBridge.Configure(ui, businessTime))
                        Debug.LogError("[VoiceIntegration] 영업 UI와 시간 시스템을 연결하지 못했습니다.", this);
                }
                else Debug.LogWarning("[VoiceIntegration] UI에 기존 시간 연결이 있습니다. 중복 연결을 추가하지 않습니다.", this);
            }
            var player = FindAnyObjectByType<PlayerRigController>();
            playerRig = player;
            if (player != null && player.InputGate != null)
            {
                var adapter = gameObject.AddComponent<VoiceCursorGate>();
                adapter.Initialize(player.InputGate);
                ui.SetExternalCursorLockGate(adapter);
            }
            else Debug.LogWarning("[VoiceIntegration] Player input gate unavailable; UI fallback remains active.", this);
            movement = employee;
            employeeAnimation = employee.GetComponentInChildren<NpcEmployeeAnimation>();
            if (angerStrikeSurface == null)
                angerStrikeSurface = ResolveCounterStrikeSurfaceFallback();
            Camera viewCam = playerRig != null ? playerRig.GetComponentInChildren<Camera>() : Camera.main;
            ui.BindEmployeeTarget(employee.transform, viewCam != null ? viewCam.transform : null);
            if (employeeStatusAnchor != null)
            {
                Transform statusTarget = employeeStatusAnchor;
                if (existingUi != null)
                {
                    // The team UI adds its own head offset; lift the integrated scene's
                    // follow point slightly so the label clears the capsule's head.
                    var offset = new GameObject("Employee Status UI Offset").transform;
                    offset.SetParent(employeeStatusAnchor, false);
                    offset.localPosition = Vector3.up * 0.3f;
                    statusTarget = offset;
                }
                ui.BindEmployeeTarget(statusTarget, viewCam != null ? viewCam.transform : null);
            }
            stressFloat = personality.stress;
            fatigueFloat = personality.fatigue;
            currentProfile = EmployeePersonaPresets.InferProfileFromTraits(personality.traits);
            employeeHomeRestPosition = employee.transform.position;
            hasEmployeeHomeRestPosition = true;
            Subscribe();
            SetupWhisper();
            aiService = new GatewayEmployeeAiService(gatewayBaseUrl);
        }

        private void OnEnable()
        {
            if (ui == null || movement == null) return;
            Subscribe();
            if (microphone != null) microphone.OnRecordStop += OnRecordingStopped;
        }

        private void Subscribe()
        {
            if (subscribed) return;
            ui.PersonaConfirmed += OnPersonaConfirmed;
            ui.TextCommandSubmitted += SubmitText;
            ui.CancelWorkRequested += OnRestWorkRequested;
            ui.VoiceRecordToggleRequested += OnVoiceRecordToggleRequested;
            ui.DayStarted += OnDayStarted;
            ui.EmployeeTaskCompleted += OnEmployeeTaskCompleted;
            movement.Finished += OnMovementFinished;
            if (employeeAnimation != null)
            {
                employeeAnimation.WalkingFallImpacted += OnWalkingFallImpacted;
                employeeAnimation.DiningBinCleaningFinished += OnDiningBinCleaningFinished;
            }
            subscribed = true;
        }

        private void OnDayStarted()
        {
            awaitingVoiceRetry = false;
            CancelWork();
            isEmployeeResting = false;
            StopEmployeeCleaningPhase();
            employeeAnimation?.SetPaused(false);
            EmotionStatRates demoRates = EmotionStatRates.CreateDemoDefault();
            stressFloat = currentProfile.InitialStress;
            fatigueFloat = demoRates.InitialFatigue;
            personality.stress = Mathf.Clamp(Mathf.RoundToInt(stressFloat), 0, 100);
            personality.fatigue = Mathf.Clamp(Mathf.RoundToInt(fatigueFloat), 0, 100);
            UpdateHud();
            Feedback(CommandFeedbackKind.Info, "V 키를 눌러 음성으로 지시하고 다시 V 키를 눌러 전송합니다. 텍스트 명령은 Tab으로 입력합니다.");
        }

        private void OnVoiceRecordToggleRequested()
        {
            if (ui == null || ui.CurrentMode != UiScreenMode.InGame || ui.IsCommandOverlayOpen ||
                ui.IsTransitionFading || ui.IsOnboardingBlocking || StoreStartupLoadingWarmup.IsWarmingUp) return;
            if (recording)
            {
                if (microphone != null) microphone.StopRecord();
            }
            else
            {
                StartRecording();
            }
        }

        private static string ModelPath(string configured)
        {
            if (string.IsNullOrWhiteSpace(configured)) return "";
            if (Application.isEditor || Path.IsPathRooted(configured))
            {
                string path = Path.GetFullPath(configured);
                return FindWhisperModel(path) ?? path;
            }

            string modelName = Path.GetFileName(configured);
            string installed = Path.Combine(Application.persistentDataPath, "EmployeeVoiceModels", modelName);
            string bundled = Path.Combine(Application.streamingAssetsPath, "EmployeeVoiceModels", modelName);
            return FindWhisperModel(installed) ?? FindWhisperModel(bundled) ?? bundled;
        }

        private static string FindWhisperModel(string path)
        {
            const string SmallModelName = "ggml-small-q5_1.bin";
            string directory = Path.GetDirectoryName(path) ?? string.Empty;
            string turbo = Path.Combine(directory, "ggml-large-v3-turbo-q5_0.bin");
            if (path.EndsWith(SmallModelName, StringComparison.OrdinalIgnoreCase) && File.Exists(turbo)) return turbo;
            if (File.Exists(path)) return path;

            string small = Path.Combine(directory, SmallModelName);
            return File.Exists(small) ? small : null;
        }

        private void SetupWhisper()
        {
            try
            {
                string path = ModelPath(whisperModelPath);
                if (!File.Exists(path)) { Debug.LogWarning("[VoiceIntegration] Whisper model missing: " + path); return; }
                bool useGpuRequested = enableWhisperGpu || path.EndsWith("ggml-large-v3-turbo-q5_0.bin", StringComparison.OrdinalIgnoreCase);
                var root = new GameObject("Whisper runtime");
                root.transform.SetParent(transform);
                root.SetActive(false);
                if (useGpuRequested && whisperGpuPrefab != null)
                {
                    whisper = Instantiate(whisperGpuPrefab, root.transform);
                    Debug.Log("[VoiceIntegration] Whisper GPU 가속을 요청합니다. 실제 사용 장치는 Whisper 초기화 로그를 확인하세요.");
                }
                else
                {
                    if (useGpuRequested) Debug.LogWarning("[VoiceIntegration] GPU 설정 프리팹이 없어 CPU 설정을 사용합니다.");
                    whisper = root.AddComponent<WhisperManager>();
                    Debug.Log("[VoiceIntegration] Whisper CPU 설정으로 시작합니다.");
                }
                // Whisper itself logs the transcript at Log level when its manager wakes up.
                if (!enableVoiceDiagnostics) whisper.logLevel = LogLevel.Warning;
                whisper.IsModelPathInStreamingAssets = false;
                whisper.ModelPath = path;
                whisper.language = "ko";
                whisper.translateToEnglish = false;
                microphone = root.AddComponent<MicrophoneRecord>();
                // Stop before the 60-second buffer can wrap, even if the user forgets to stop.
                microphone.maxLengthSec = 60;
                microphone.loop = true;
                microphone.echo = false;
                microphone.useVad = false;
                microphone.OnRecordStop += OnRecordingStopped;
                root.SetActive(true);
            }
            catch (Exception ex) { Debug.LogError("[VoiceIntegration] Whisper setup: " + ex.Message); }
        }

        private void Update()
        {
            if (ui == null) return;
            if (ui.CurrentMode != UiScreenMode.InGame)
            {
                if (processing || recording || activeMove != 0 || dialogueCancellation != null) CancelWork();
                if (angerTimeRemaining > 0f) EndAngerReaction();
                CancelEmployeeMistakes();
                ClearEmployeePhoneProp();
                return;
            }
            if (ui.IsTransitionFading || ui.IsOnboardingBlocking || StoreStartupLoadingWarmup.IsWarmingUp)
            {
                if (recording)
                {
                    recording = false;
                    microphone?.StopRecord();
                    ui.PushVoiceStage(VoiceProcessStage.Idle, "");
                }
                UpdateEmployeeAnimation();
                return;
            }
            TickWalkingMistakes();
            UpdateEmployeeAnimation();
            TickEmployeePhoneProp(Time.deltaTime);
            if (recording && !Application.isFocused)
            {
                recording = false;
                microphone.StopRecord();
                ui.PushVoiceStage(VoiceProcessStage.Idle, "");
                Feedback(CommandFeedbackKind.Info, "포커스가 해제되어 녹음이 취소됐습니다.");
                return;
            }
            if (recording && Time.realtimeSinceStartup - recordingStartedAt >= MaxRecordingSeconds)
            {
                Debug.Log("[VoiceIntegration] Maximum recording duration reached; stopping.");
                microphone.StopRecord();
                return;
            }
            if (!ui.IsPauseMenuOpen && !ui.IsSettingsOpen && Time.deltaTime > 0f)
            {
                TickContinuousEmotionAndRevenue(Time.deltaTime);
                if (ui.CurrentMode != UiScreenMode.InGame) return;
            }
            if (activeMove != 0)
            {
                MovementSnapshot snapshot = movement.Snapshot;
                StaffMoveBadge next = snapshot.State == MoveState.Moving || snapshot.State == MoveState.Planning
                    ? StaffMoveBadge.Moving : badge;
                if (next != badge) { badge = next; UpdateHud(); }
            }
            if (Application.isFocused && cursorWasLocked && Cursor.lockState == CursorLockMode.Locked &&
                !ui.IsCommandOverlayOpen && Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
                SelectDestination();
            if (enableVoiceDiagnostics && !ui.IsCommandOverlayOpen && Keyboard.current != null)
            {
                if (Keyboard.current.f10Key.wasPressedThisFrame) _ = CompareDiagnosticTranscriptions();
                if (Keyboard.current.f11Key.wasPressedThisFrame) _ = CompareVocabularyTranscriptions();
            }
        }

        private void TickContinuousEmotionAndRevenue(float deltaTime)
        {
            bool isResting = activeWorkRole == StaffWorkRole.Idle && activeMove == 0;
            EmotionStatRates rates = EmotionStatRates.CreateDemoDefault();

            // 업무 대기/진행 중에는 초당 스트레스·피로를 자동 누적하지 않고,
            // 휴식 중 자연 회복만 적용한다. 업무 스트레스·피로는 실제 업무 완수 시(결제 1건/진열 1회 등) 증가한다.
            float stressDelta = isResting
                ? StressRules.EvaluateContinuousStressDelta(
                    StaffWorkRole.Idle,
                    isStoreCrowdedOrNoisy: false,
                    currentProfile,
                    rates,
                    deltaTime)
                : 0f;
            float fatigueDelta = isResting
                ? EvaluateFatigueDelta(true, rates, currentProfile, workFatigueMultiplier, deltaTime)
                : 0f;

            int prevStress = personality.stress;
            int prevFatigue = personality.fatigue;

            stressFloat = StressRules.ClampStat(stressFloat + stressDelta);
            fatigueFloat = StressRules.ClampStat(fatigueFloat + fatigueDelta);
            personality.stress = Mathf.Clamp(Mathf.RoundToInt(stressFloat), 0, 100);
            personality.fatigue = Mathf.Clamp(Mathf.RoundToInt(fatigueFloat), 0, 100);

            ui.RecordWorkSample(activeWorkRole, stressFloat, deltaTime);

            if (personality.stress != prevStress || personality.fatigue != prevFatigue)
            {
                UpdateHud();
            }

            if (stressFloat >= StoreEndingRules.StressOverflowThreshold)
            {
                TriggerStressOverflowEnding();
            }
        }

        private void OnEmployeeTaskCompleted(StaffWorkRole completedRole)
        {
            if (ui == null || ui.CurrentMode != UiScreenMode.InGame) return;
            ApplyTaskCompletionStressAndFatigue(completedRole);
        }

        private bool ApplyTaskCompletionStressAndFatigue(StaffWorkRole completedRole)
        {
            float stressDelta = StressRules.EvaluateTaskCompletionStressDelta(completedRole, currentProfile);
            float fatigueDelta = StressRules.EvaluateTaskCompletionFatigueDelta(completedRole, workFatigueMultiplier);
            if (Mathf.Abs(stressDelta) <= 0.001f && Mathf.Abs(fatigueDelta) <= 0.001f)
            {
                return false;
            }

            float previousStress = stressFloat;
            stressFloat = StressRules.ClampStat(stressFloat + stressDelta);
            fatigueFloat = StressRules.ClampStat(fatigueFloat + fatigueDelta);
            personality.stress = Mathf.Clamp(Mathf.RoundToInt(stressFloat), 0, 100);
            personality.fatigue = Mathf.Clamp(Mathf.RoundToInt(fatigueFloat), 0, 100);
            UpdateHud();

            if (stressFloat >= StoreEndingRules.StressOverflowThreshold)
            {
                TriggerStressOverflowEnding();
                return true;
            }

            if (previousStress < StressRules.AngerThreshold && stressFloat >= StressRules.AngerThreshold)
                StartAngerReaction();

            return false;
        }

        internal static float EvaluateFatigueDelta(bool isResting, EmotionStatRates rates,
            EmployeePersonalityProfile profile, float multiplier, float deltaTime)
        {
            return isResting
                ? -rates.RestFatigueRecoveryPerSecond * profile.RestRecoveryMultiplier * deltaTime
                : rates.WorkFatiguePerSecond * multiplier * deltaTime;
        }

        private bool ApplyCommandStressAndCheckOverflow(UtteranceTone tone, StoreCommandIntent commandIntent, StaffWorkRole targetRole, bool isInsult = false)
        {
            float delta = StressRules.EvaluateCommandStressDelta(
                commandIntent,
                tone,
                activeWorkRole,
                targetRole,
                currentProfile);

            if (isInsult)
            {
                delta += StressRules.EvaluateInsultExtraStressDelta(currentProfile);
                personality.loyalty = Mathf.Clamp(personality.loyalty - 8, 0, 100);
            }

            return ApplyStressAndCheckOverflow(delta);
        }

        internal static float ConversationStressDelta(UtteranceTone tone, EmployeePersonalityProfile profile, float scale)
        {
            float multiplier = Mathf.Max(0f, scale);
            switch (tone)
            {
                case UtteranceTone.PoliteOrPraise: return -StressRules.PraiseBaseRecovery * profile.PraiseRecoveryMultiplier * multiplier;
                case UtteranceTone.HarshOrNagging: return StressRules.HarshCommandBasePenalty * profile.HarshToneMultiplier * multiplier;
                default: return 0f;
            }
        }

        private bool ApplyConversationToneAndCheckOverflow(UtteranceTone tone, bool isInsult = false)
        {
            float scale = tone == UtteranceTone.PoliteOrPraise ? conversationStressRecoveryScale : conversationStressIncreaseScale;
            float delta = ConversationStressDelta(tone, currentProfile, scale);
            if (isInsult)
            {
                delta += StressRules.EvaluateInsultExtraStressDelta(currentProfile) * Mathf.Max(0f, scale);
                personality.loyalty = Mathf.Clamp(personality.loyalty - 8, 0, 100);
            }
            return ApplyStressAndCheckOverflow(delta);
        }

        private bool ApplyStressAndCheckOverflow(float delta)
        {
            float previousStress = stressFloat;
            if (Mathf.Abs(delta) > 0.001f)
            {
                stressFloat = StressRules.ClampStat(stressFloat + delta);
                personality.stress = Mathf.Clamp(Mathf.RoundToInt(stressFloat), 0, 100);
                UpdateHud();
            }

            if (stressFloat >= StoreEndingRules.StressOverflowThreshold)
            {
                TriggerStressOverflowEnding();
                return true;
            }

            if ((previousStress < StressRules.AngerThreshold && stressFloat >= StressRules.AngerThreshold) ||
                (stressFloat >= StressRules.AngerThreshold && delta >= 10f && angerTimeRemaining <= 0f))
                StartAngerReaction();
            return false;
        }

        public bool TryTriggerNextAngerReactionPreview(out AngerGesture playedGesture, out bool fellBackFromCounterStrike)
        {
            playedGesture = default;
            fellBackFromCounterStrike = false;
            if (employeeAnimation == null && employee != null)
                employeeAnimation = employee.GetComponentInChildren<NpcEmployeeAnimation>();
            if (employee == null || employeeAnimation == null || !employeeAnimation.CanPlay(NpcAnimationState.Anger))
                return false;

            if (angerTimeRemaining > 0f)
                EndAngerReaction();

            isEmployeeResting = false;
            return StartAngerReactionInternal(out playedGesture, out fellBackFromCounterStrike);
        }

        private void StartAngerReaction()
        {
            StartAngerReactionInternal(out _, out _);
        }

        private bool StartAngerReactionInternal(out AngerGesture playedGesture, out bool fellBackFromCounterStrike)
        {
            playedGesture = default;
            fellBackFromCounterStrike = false;
            if (employeeAnimation == null || !employeeAnimation.CanPlay(NpcAnimationState.Anger))
                return false;

            isEmployeeResting = false;
            employee.SetReactionPaused(true);
            AngerGesture selected = (AngerGesture)(nextAngerGesture++ % 4);
            if (selected == AngerGesture.CounterStrike && !TryGetCounterStrikeTarget())
            {
                fellBackFromCounterStrike = true;
                selected = AngerGesture.Shout;
            }

            angerGesture = selected;
            playedGesture = selected;
            if (angerGesture != AngerGesture.CounterStrike)
                FacePlayerHorizontally();

            employeeAnimation.Play(angerGesture == AngerGesture.Shout ? NpcAnimationState.Anger : NpcAnimationState.Idle);
            employeeAnimation.SetAngerGesture(angerGesture, 0f, AngerReactionTarget());
            angerTimeRemaining = angerDuration = Mathf.Max(0.1f, angerReactionSeconds);
            return true;
        }

        private void FacePlayerHorizontally()
        {
            if (employee == null) return;
            Camera view = playerRig != null ? playerRig.GetComponentInChildren<Camera>() : Camera.main;
            Vector3 lookPos = playerRig != null
                ? playerRig.transform.position
                : (view != null ? view.transform.position : employee.transform.position + employee.transform.forward);
            Vector3 toward = lookPos - employee.transform.position;
            toward.y = 0f;
            if (toward.sqrMagnitude > 0.001f)
                employee.transform.rotation = Quaternion.LookRotation(toward.normalized, Vector3.up);
        }

        private Collider ResolveCounterStrikeSurfaceFallback()
        {
            GameObject mapRoot = GameObject.Find("ConvenienceStore_Map");
            Transform checkout = mapRoot != null ? mapRoot.transform.Find("Checkout_1") : null;
            if (checkout == null)
                checkout = GameObject.Find("Checkout_1")?.transform;
            if (checkout == null)
                return null;

            foreach (string childName in new[] { "Counter_Top", "Counter_Base" })
            {
                Transform child = checkout.Find(childName);
                Collider col = child != null ? child.GetComponent<Collider>() : null;
                if (col != null && col.enabled && col.gameObject.activeInHierarchy)
                    return col;
            }

            foreach (Collider col in checkout.GetComponentsInChildren<Collider>(false))
            {
                if (col == null || !col.enabled || col.isTrigger) continue;
                float topY = col.bounds.max.y - employee.transform.position.y;
                if (topY >= 0.65f && topY <= 1.30f)
                    return col;
            }

            return null;
        }

        private bool TryGetCounterStrikeTarget()
        {
            if (angerStrikeSurface == null)
                angerStrikeSurface = ResolveCounterStrikeSurfaceFallback();
            if (angerStrikeSurface == null || !angerStrikeSurface.enabled ||
                !angerStrikeSurface.gameObject.activeInHierarchy) return false;

            var bounds = angerStrikeSurface.bounds;
            var position = employee.transform.position;
            var edge = bounds.ClosestPoint(new Vector3(position.x, bounds.max.y, position.z));
            var toward = edge - new Vector3(position.x, edge.y, position.z);
            if (toward.sqrMagnitude < 0.001f || toward.sqrMagnitude > 0.90f ||
                edge.y - position.y < 0.65f || edge.y - position.y > 1.25f)
                return false;

            employee.transform.rotation = Quaternion.LookRotation(toward);
            angerStrikeTarget = edge + toward.normalized * 0.08f;
            return true;
        }

        private void UpdateEmployeeAnimation()
        {
            bool animationPaused = ui != null && (ui.IsPauseMenuOpen || ui.IsSettingsOpen || ui.IsTransitionFading);
            if (employeeAnimation != null)
                employeeAnimation.SetPaused(animationPaused);
            if (animationPaused)
                return;

            if (angerTimeRemaining > 0f)
            {
                angerTimeRemaining -= Time.deltaTime;
                if (angerTimeRemaining > 0f && employeeAnimation != null && employeeAnimation.isActiveAndEnabled)
                {
                    employeeAnimation.SetAngerGesture(angerGesture, 1f - angerTimeRemaining / angerDuration, AngerReactionTarget());
                    return;
                }
                EndAngerReaction();
            }

            if (employeeAnimation == null || !employeeAnimation.isActiveAndEnabled || !employee.isActiveAndEnabled)
                return;

            var velocity = employee.Snapshot.ActualVelocity;
            float horizontalSpeedSquared = velocity.X * velocity.X + velocity.Z * velocity.Z;
            if (employeeAnimation.IsPlayingEvent)
            {
                if (!employeeAnimation.IsPlayingWalkingFall &&
                    !employeeAnimation.IsCleaningDiningBin &&
                    horizontalSpeedSquared > 0.04f)
                {
                    employeeAnimation.ClearEvent();
                }
                else
                {
                    return;
                }
            }

            if (pendingContinueCleanAfterEvent && activeMove == 0 && cleanAnimationRemaining <= 0f)
            {
                pendingContinueCleanAfterEvent = false;
                int prevCleanId = lastCompletedCleanSpillId;
                lastCompletedCleanSpillId = -1;
                if (autoContinueCleaning &&
                    TryDispatchNextCleanTarget(GetComponent<IntegratedNpcSession>(), prevCleanId))
                {
                    return;
                }
                autoContinueCleaning = false;
            }

            if (horizontalSpeedSquared > 0.01f)
            {
                if (cleanAnimationRemaining > 0f || pendingCleanFinishSpillId >= 0)
                {
                    StopEmployeeCleaningPhase();
                }
                isEmployeeResting = false;
                if (employeeAnimation.CurrentState != NpcAnimationState.Walk)
                    employeeAnimation.Play(NpcAnimationState.Walk);
                return;
            }

            if (activeMove == 0 &&
                (employeeAnimation.CurrentState == NpcAnimationState.Stock ||
                 employeeAnimation.CurrentState == NpcAnimationState.Point))
            {
                return;
            }

            if (cleanAnimationRemaining > 0f)
            {
                cleanAnimationRemaining = Mathf.Max(0f, cleanAnimationRemaining - Time.deltaTime);
                float totalDur = Mathf.Max(0.1f, cleanAnimationTotalDuration);
                float progress01 = Mathf.Clamp01(1f - (cleanAnimationRemaining / totalDur));
                var integratedClean = GetComponent<IntegratedNpcSession>();

                if (pendingCleanFinishSpillId >= 0)
                {
                    bool stillExists = integratedClean != null &&
                        integratedClean.UpdateEmployeeSpillCleaning(
                            pendingCleanFinishSpillId,
                            employee.transform.position,
                            progress01,
                            isCleaning: cleanAnimationRemaining > 0f);
                    if (!stillExists && cleanAnimationRemaining > 0f)
                    {
                        // 점장이 먼저 청소를 끝냈을 경우 즉시 청소 모션·사운드 종료 후 남은 오염 확인
                        int skippedSpillId = pendingCleanFinishSpillId;
                        StopEmployeeCleaningPhase();
                        activeWorkRole = StaffWorkRole.Idle;
                        UpdateHud();
                        if (autoContinueCleaning && TryDispatchNextCleanTarget(integratedClean, skippedSpillId))
                        {
                            return;
                        }
                        autoContinueCleaning = false;
                        return;
                    }
                }

                if (cleanAnimationRemaining > 0f)
                {
                    if (employeeAnimation.CanPlay(NpcAnimationState.Clean) &&
                        employeeAnimation.CurrentState != NpcAnimationState.Clean)
                    {
                        employeeAnimation.Play(NpcAnimationState.Clean);
                    }
                    return;
                }

                // 2.6초 청소 모션 완료 시 실제 바닥 오염 제거 및 사운드 종료
                if (pendingCleanFinishSpillId >= 0)
                {
                    int completedSpillId = pendingCleanFinishSpillId;
                    pendingCleanFinishSpillId = -1;
                    integratedClean?.UpdateEmployeeSpillCleaning(completedSpillId, employee.transform.position, 1f, isCleaning: false);
                    int remainingSpills = 0;
                    bool cleaned = integratedClean != null &&
                        integratedClean.TryCompleteClean(completedSpillId, employee.transform.position, out remainingSpills);
                    activeWorkRole = StaffWorkRole.Idle;
                    string cleanMsg = cleaned
                        ? (remainingSpills > 0
                            ? $"바닥 오염 청소를 완료했습니다. (남은 오염 {remainingSpills}곳)"
                            : "바닥 오염 청소를 완료했습니다.")
                        : "해당 오염은 이미 처리되었습니다.";
                    Feedback(CommandFeedbackKind.Accepted, cleanMsg);
                    UpdateHud();
                    if (cleaned && ApplyTaskCompletionStressAndFatigue(StaffWorkRole.Other))
                    {
                        autoContinueCleaning = false;
                        return;
                    }
                    if (autoContinueCleaning && TryDispatchNextCleanTarget(integratedClean, completedSpillId))
                    {
                        return;
                    }
                    autoContinueCleaning = false;
                }
                else
                {
                    integratedClean?.SetEmployeeSweepAudioActive(false);
                }
            }

            if (activeMove == 0 &&
                (employeeAnimation.CurrentState == NpcAnimationState.Stock ||
                 employeeAnimation.CurrentState == NpcAnimationState.Checkout))
                return;

            var targetState = isEmployeeResting && activeMove == 0 ? NpcAnimationState.Rest : NpcAnimationState.Idle;
            if (employeeAnimation.CurrentState != targetState) employeeAnimation.Play(targetState);
        }

        private void TickWalkingMistakes()
        {
            if (walkingFallSuspended)
            {
                if (employeeAnimation != null && employeeAnimation.IsPlayingWalkingFall) return;
                ResumeAfterWalkingFall();
            }

            if (angerTimeRemaining > 0f || employeeAnimation == null || !employeeAnimation.isActiveAndEnabled ||
                !employee.isActiveAndEnabled || ui.IsPauseMenuOpen || ui.IsSettingsOpen || ui.IsOnboardingBlocking ||
                ui.IsTransitionFading || ui.IsExternalModalOpen)
                return;

            var snapshot = employee.Snapshot;
            var velocity = snapshot.ActualVelocity;
            if (snapshot.State != MoveState.Moving || velocity.X * velocity.X + velocity.Z * velocity.Z <= 0.01f)
            {
                employeeAnimation.ResetWalkingFallCheck();
                return;
            }

            if (!employeeAnimation.TryRollWalkingFall(Time.deltaTime)) return;
            walkingFallSuspended = true;
            employee.SetReactionPaused(true);
        }

        private void OnWalkingFallImpacted(float stressGain)
        {
            if (walkingFallSuspended && ui != null && ui.CurrentMode == UiScreenMode.InGame && stressGain > 0f)
                ApplyStressAndCheckOverflow(stressGain);
        }

        private void ResumeAfterWalkingFall()
        {
            if (!walkingFallSuspended) return;
            walkingFallSuspended = false;
            if (employee != null) employee.SetReactionPaused(angerTimeRemaining > 0f);
        }

        private void CancelEmployeeMistakes()
        {
            if (employeeAnimation != null) employeeAnimation.CancelMistakes();
            ResumeAfterWalkingFall();
        }

        private bool TryHandleStockSlip(EmployeeAction finishedAction, NpcStockPlacement? placement)
        {
            if (employeeAnimation == null) return false;
            if (finishedAction == EmployeeAction.MISTAKE)
            {
                employeeAnimation.PlayStockSlip(placement: placement);
                return false;
            }
            if (!employeeAnimation.TryRollStockSlip(placement: placement)) return false;

            badge = StaffMoveBadge.Arrived;
            activeWorkRole = StaffWorkRole.Idle;
            currentAction = "MISTAKE";
            Feedback(CommandFeedbackKind.SystemOrMoveError, "상품을 놓쳐 이번 진열에 실패했습니다.");
            UpdateHud();
            return true;
        }

        private Vector3 AngerReactionTarget() => angerGesture == AngerGesture.Finger
            ? (playerRig != null ? playerRig.transform.position : employee.transform.position + employee.transform.forward)
            : angerStrikeTarget;

        private void EndAngerReaction()
        {
            angerTimeRemaining = 0f;
            if (employee != null) employee.SetReactionPaused(false);
            if (employeeAnimation != null)
            {
                employeeAnimation.SetAngerGesture(AngerGesture.Shout, 0f, Vector3.zero);
                employeeAnimation.Play(NpcAnimationState.Idle);
            }
        }

        private void TriggerStressOverflowEnding()
        {
            CancelWork();
            ui.CompleteDayAndShowSettlement(stressFloat);
            ui.ShowEndingScreen();
        }

        private void LateUpdate()
        {
            cursorWasLocked = Application.isFocused && ui != null && ui.CurrentMode == UiScreenMode.InGame &&
                !ui.IsCommandOverlayOpen && Cursor.lockState == CursorLockMode.Locked;
        }

        private void SelectDestination()
        {
            selectedDestination = null;
            Camera view = playerRig != null ? playerRig.GetComponentInChildren<Camera>() : Camera.main;
            if (view == null) { Feedback(CommandFeedbackKind.SystemOrMoveError, "플레이어 카메라를 찾지 못했습니다."); return; }
            RaycastHit[] hits = Physics.RaycastAll(view.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f)), 100f, ~0, QueryTriggerInteraction.Ignore);
            Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            foreach (RaycastHit hit in hits)
            {
                if (playerRig != null && hit.collider.transform.IsChildOf(playerRig.transform)) continue;
                NavMeshAgent agent = employee.GetComponent<NavMeshAgent>();
                if (hit.normal.y < 0.7f || agent == null ||
                    !NavMesh.SamplePosition(hit.point, out NavMeshHit navHit, 0.5f,
                        new NavMeshQueryFilter { agentTypeID = agent.agentTypeID, areaMask = agent.areaMask })) break;
                selectedDestination = navHit.position;
                Feedback(CommandFeedbackKind.Info, "이동 위치를 지정했습니다. [V]를 누르고 '저기로 가'라고 말씀해 주세요.");
                return;
            }
            Feedback(CommandFeedbackKind.Info, "이동 가능한 바닥을 조준해 다시 클릭해 주세요.");
        }

        private void StartRecording()
        {
            if (recording) return;
            if (transcriptionInFlight || (processing && !inferenceInFlight)) { Feedback(CommandFeedbackKind.Info, "이전 음성을 처리 중입니다."); return; }
            if (whisper == null || microphone == null || !whisper.IsLoaded)
            { Feedback(CommandFeedbackKind.SystemOrMoveError, "음성 모델을 사용할 수 없거나 로딩 중입니다."); return; }
            if (Microphone.devices.Length == 0)
            { Feedback(CommandFeedbackKind.SystemOrMoveError, "마이크를 찾지 못했습니다."); return; }
            try
            {
                if (!string.IsNullOrWhiteSpace(microphoneDeviceName))
                {
                    string selected = microphoneDeviceName.Trim();
                    if (Array.IndexOf(Microphone.devices, selected) < 0)
                    {
                        Feedback(CommandFeedbackKind.SystemOrMoveError, "지정한 마이크를 찾지 못했습니다. Inspector의 마이크 이름을 확인해 주세요.");
                        return;
                    }
                    microphone.SelectedMicDevice = selected;
                }
                else microphone.SelectedMicDevice = null;
                SupersedePendingDecision();
                CancelDialogue();
                Debug.Log("[VoiceIntegration] 마이크: " + (microphone.SelectedMicDevice ?? "시스템 기본 장치") +
                    " | 사용 가능: " + string.Join(", ", Microphone.devices));
                transcript = "";
                recordedDestination = selectedDestination;
                recording = true;
                recordingStartedAt = Time.realtimeSinceStartup;
                microphone.StartRecord();
                ui.PushVoiceStage(VoiceProcessStage.Listening, "");
                Feedback(CommandFeedbackKind.Info, "녹음 중입니다. 다시 V 키를 누르면 인식합니다. (최대 55초)");
            }
            catch (Exception ex) { recording = false; Feedback(CommandFeedbackKind.SystemOrMoveError, "녹음 실패: " + ex.Message); }
        }

        private async void OnRecordingStopped(AudioChunk audio)
        {
            if (!recording || !isActiveAndEnabled) return;
            var inputTimer = Stopwatch.StartNew();
            string requestId = Guid.NewGuid().ToString("D");
            recording = false;
            processing = true;
            transcriptionInFlight = true;
            bool ownsTranscription = true;
            Vector3? utteranceDestination = recordedDestination;
            int request = generation;
            ui.PushVoiceStage(VoiceProcessStage.Processing, "");
            try
            {
                if (audio.Data == null || audio.Data.Length == 0) throw new InvalidOperationException("녹음된 음성이 없습니다.");
                LogAudioSummary(audio);
                if (enableVoiceDiagnostics && audio.Frequency > 0 && audio.Channels > 0 && audio.Data.Length % audio.Channels == 0)
                {
                    diagnosticAudio = (float[])audio.Data.Clone();
                    diagnosticFrequency = audio.Frequency;
                    diagnosticChannels = audio.Channels;
                    Debug.Log("[VoiceIntegration] 진단 녹음 준비: F10 음량 비교, F11 단어 문맥 비교. 파일은 저장하지 않습니다.");
                }
                if (!TryPrepareAudio(audio.Data, out float[] prepared, out float gain))
                {
                    Fail(CommandFeedbackKind.RecognitionFailed, "마이크 입력이 너무 작거나 없습니다. 입력 장치와 음량을 확인해 주세요.");
                    return;
                }
                if (!boostQuietInput) { prepared = audio.Data; gain = 1f; }
                Debug.Log("[VoiceIntegration] 음성 입력 보정 배율: " + gain.ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
                whisper.initialPrompt = useWhisperVocabulary ? BuildWhisperVocabulary() : "";
                var whisperTimer = System.Diagnostics.Stopwatch.StartNew();
                WhisperResult result = await whisper.GetTextAsync(prepared, audio.Frequency, audio.Channels);
                whisperTimer.Stop();
                Debug.Log("[VoiceIntegration] timing requestId=" + requestId + " whisper_ms=" + whisperTimer.ElapsedMilliseconds);
                transcriptionInFlight = false;
                ownsTranscription = false;
                if (!IsCurrent(request)) return;
                if (result == null || string.IsNullOrWhiteSpace(result.Result))
                { Fail(CommandFeedbackKind.RecognitionFailed, "음성을 이해하지 못했습니다. 다시 말씀해 주세요."); return; }
                transcript = result.Result.Trim();
                if (enableVoiceDiagnostics) Debug.Log("[VoiceIntegration] Recognized: " + transcript);
                ui.PushVoiceStage(VoiceProcessStage.Processing, transcript);
                processing = false;
                await ProcessText(transcript, utteranceDestination, requestId, inputTimer, fromMicrophone: true);
            }
            catch (Exception ex) { if (IsCurrent(request)) Fail(CommandFeedbackKind.SystemOrMoveError, "음성 인식 실패: " + ex.Message); }
            finally { if (ownsTranscription) transcriptionInFlight = false; }
        }

        private void SubmitText(string text)
        {
            if (recording || transcriptionInFlight || (processing && !inferenceInFlight)) { Feedback(CommandFeedbackKind.Info, "이전 명령을 처리 중입니다."); return; }
            SupersedePendingDecision();
            CancelDialogue();
            transcript = text ?? "";
            _ = ProcessText(transcript, selectedDestination, Guid.NewGuid().ToString("D"), Stopwatch.StartNew());
        }

        private bool TryRequestVoiceRepeat(string text)
        {
            if (awaitingVoiceRetry)
            {
                awaitingVoiceRetry = false;
                return false;
            }
            if (voiceRepeatChancePercent <= 0 ||
                !EmployeePersonaPresets.HasSpokenLanguageDifficulty(personality.traits) ||
                UnityEngine.Random.Range(0, 100) >= voiceRepeatChancePercent) return false;

            // 인식은 성공했다. 기존 업무를 중단하거나 새 지시를 AI에 보내지 않고 되묻는다.
            awaitingVoiceRetry = true;
            ui.PushVoiceStage(VoiceProcessStage.Idle, text);
            ui.PushCommandFeedback(new VoiceCommandFeedback(CommandFeedbackKind.Info, text, "ASK_REPEAT",
                "직원이 지시를 이해하지 못했습니다. 다시 말하거나 Tab으로 입력하세요.",
                "사장님, 잘 못 알아들었어요. 한 번만 더 말씀해 주실래요?"));
            return true;
        }

        private async Task ProcessText(string text, Vector3? destination, string requestId, Stopwatch inputTimer,
            bool fromMicrophone = false)
        {
            if (ui == null || ui.CurrentMode != UiScreenMode.InGame) return;
            if (string.IsNullOrWhiteSpace(text) || text.Length > 512)
            { Fail(CommandFeedbackKind.RecognitionFailed, "명령을 1~512자로 다시 말씀해 주세요."); return; }
            var decisionTimer = Stopwatch.StartNew();
            void LogDecision(string actionName)
            {
                Debug.Log("[VoiceIntegration] timing requestId=" + requestId + " action=" + actionName +
                    " decision_total_ms=" + decisionTimer.ElapsedMilliseconds + " input_to_decision_ms=" + inputTimer.ElapsedMilliseconds);
            }
            bool isRestRequest = IsRestCommand(text, personality.employeeName);
            bool cancelledImmediately = isRestRequest || IsCancelCommand(text, personality.employeeName);
            bool namedDiningBin = diningWasteBin != null && IsDiningBinCommand(text, personality.employeeName);
            if (cancelledImmediately)
            {
                bool hadWork = activeMove != 0 || activeWorkRole != StaffWorkRole.Idle || inferenceInFlight;
                CancelWork();
                if (isRestRequest)
                {
                    StartMovingToRestPosition(emitFeedback: true);
                    LogDecision("CANCEL");
                }
                else
                {
                    LogDecision("CANCEL");
                    Feedback(CommandFeedbackKind.Info, hadWork ? "직원에게 진행 중인 작업 중지를 요청했습니다." : "현재 진행 중인 작업이 없습니다.");
                }
            }
            if (processing || inferenceInFlight) { Feedback(CommandFeedbackKind.Info, "이전 명령을 처리 중입니다."); return; }
            if (fromMicrophone && !cancelledImmediately && TryRequestVoiceRepeat(text)) return;
            if (aiService == null) aiService = new GatewayEmployeeAiService(gatewayBaseUrl);
            processing = true;
            inferenceInFlight = true;
            int request = generation;
            var cancellation = new CancellationTokenSource();
            decisionCancellation = cancellation;
            // 마이크 발화는 인식 직후 이미 대화 기록에 추가됐다.
            if (!fromMicrophone || cancelledImmediately) ui.PushVoiceStage(VoiceProcessStage.Processing, text);
            try
            {
                var snapshot = new EmployeeAiRequest(requestId, text, personality, activeWorkRole, activeMove != 0);
                EmployeeDecision response;
                var classifierTimer = Stopwatch.StartNew();
                try
                {
                    response = namedDiningBin
                        ? new EmployeeDecision("CLEAN", "DEFAULT", "NEUTRAL", "ACCEPT_NORMAL")
                        : await aiService.ClassifyAsync(snapshot, cancellation.Token);
                }
                finally
                {
                    Debug.Log("[VoiceIntegration] timing requestId=" + requestId + " classify_rtt_ms=" + classifierTimer.ElapsedMilliseconds);
                }
                if (!IsCurrent(request)) return;
                while (recording || transcriptionInFlight) { await Task.Yield(); if (!IsCurrent(request)) return; }
                string intent = response.Intent, taskTarget = response.Target, toneName = response.Tone;
                if (!TryValidateDecision(intent, taskTarget, toneName, response.Reaction, out EmployeeAction proposal) || !TryMapTone(toneName, out UtteranceTone tone))
                { Fail(CommandFeedbackKind.RecognitionFailed, "명령 해석에 실패했습니다. 다시 말씀해 주세요."); return; }
                bool isInsult = string.Equals(toneName, "INSULT", StringComparison.OrdinalIgnoreCase);
                Debug.Log("[VoiceIntegration] 명령 해석: " + intent + "|" + taskTarget + "|" + toneName + "|" + response.Reaction);
                if (cancelledImmediately) intent = "CANCEL";
                if (!cancelledImmediately &&
                    (intent == "RESTOCK" || intent == "CLEAN" || intent == "CASHIER" || intent == "EVENT" || intent == "MOVE" || intent == "CANCEL") &&
                    (IsMixedCommand(text) || HasNegation(text)))
                { Fail(CommandFeedbackKind.Info, "중지와 새 업무를 나누어 말씀해 주세요."); return; }
                if (intent == "CANCEL")
                {
                    bool restIntent = isRestRequest || (!HasNegation(text) && (text.Contains("쉬") || text.Contains("휴식")));
                    if (!cancelledImmediately)
                    {
                        bool hadWork = activeMove != 0 || activeWorkRole != StaffWorkRole.Idle;
                        CancelWork();
                        if (restIntent)
                        {
                            StartMovingToRestPosition(emitFeedback: true);
                        }
                        else
                        {
                            Feedback(CommandFeedbackKind.Info, hadWork ? "직원에게 진행 중인 작업 중지를 요청했습니다." : "현재 진행 중인 작업이 없습니다.");
                        }
                        LogDecision("CANCEL");
                        request = generation;
                    }
                    if (ApplyConversationToneAndCheckOverflow(tone, isInsult)) return;
                    StartConversationDialogue(text, intent, toneName, restIntent ? "네, 제 자리로 가서 쉴게요." : "네, 멈출게요.", request, requestId);
                    return;
                }
                if (IsVagueCommand(text, personality.employeeName) && intent != "UNSUPPORTED")
                    intent = "CLARIFY";
                if ((intent == "CLARIFY" || (intent == "RESTOCK" && !IsRestockTarget(taskTarget))) &&
                    IsGenericRestockRequest(text, personality.employeeName) && !HasNegation(text) && !IsMixedCommand(text))
                {
                    var integrated = GetComponent<IntegratedNpcSession>();
                    string autoTarget = "SNACK";
                    if (integrated != null && integrated.TryResolveMostNeededRestockTarget(out string neededTarget))
                    {
                        autoTarget = neededTarget;
                    }
                    intent = "RESTOCK";
                    taskTarget = autoTarget;
                    if (!IsReaction(proposal)) proposal = EmployeeAction.ACCEPT_NORMAL;
                    Debug.Log("[VoiceIntegration] 품목 미지정 진열 명령 → 부족 매대 자동 선택: " + autoTarget);
                }
                if ((intent == "CLARIFY" || intent == "UNSUPPORTED" || intent == "TALK") &&
                    IsCustomerGuideCommand(text, personality.employeeName) && !HasNegation(text) && !IsMixedCommand(text))
                {
                    var integrated = GetComponent<IntegratedNpcSession>();
                    if (integrated != null && integrated.HasActiveCustomerQuestion())
                    {
                        intent = "EVENT";
                        taskTarget = "GUIDE_CUSTOMER";
                        if (!IsReaction(proposal)) proposal = EmployeeAction.ACCEPT_NORMAL;
                        Debug.Log("[VoiceIntegration] 질문 손님 안내 명령 → EVENT/GUIDE_CUSTOMER 연결");
                    }
                }
                if (intent == "TALK")
                {
                    if (ApplyConversationToneAndCheckOverflow(tone, isInsult)) return;
                    LogDecision("TALK");
                    ui.PushVoiceStage(VoiceProcessStage.Completed, text);
                    StartConversationDialogue(text, intent, toneName, "네, 듣고 있어요.", request, requestId);
                    return;
                }
                if (intent == "CLARIFY")
                {
                    if (ApplyCommandStressAndCheckOverflow(tone, StoreCommandIntent.Clarify, StaffWorkRole.Idle, isInsult)) return;
                    LogDecision("CLARIFY");
                    Fail(CommandFeedbackKind.Info, "어떤 업무인지 다시 말씀해 주세요.");
                    StartConversationDialogue(text, intent, toneName, "어떤 업무인지 다시 말씀해 주세요.", request, requestId);
                    return;
                }
                if (intent == "UNSUPPORTED")
                {
                    if (ApplyCommandStressAndCheckOverflow(tone, StoreCommandIntent.Unsupported, StaffWorkRole.Idle, isInsult)) return;
                    LogDecision("UNSUPPORTED");
                    Fail(CommandFeedbackKind.Info, "아직 지원하지 않는 업무입니다. 진열, 청소, 계산, 캐셔 또는 이동을 말씀해 주세요.");
                    StartConversationDialogue(text, intent, toneName, "그 업무는 아직 할 수 없어요.", request, requestId);
                    return;
                }
                if (intent == "MOVE")
                {
                    if (ApplyConversationToneAndCheckOverflow(tone, isInsult)) return;
                    if (activeMove != 0 && activeMoveIsRest) CancelActiveRestMoveIfNeeded();
                    if (activeMove != 0 || diningBinWork == DiningBinWork.Cleaning)
                    { Fail(CommandFeedbackKind.Info, "직원이 이미 작업 중입니다. 먼저 취소해 주세요."); return; }
                    if (taskTarget != "CLICKED" || !destination.HasValue)
                    { Fail(CommandFeedbackKind.Info, "이동할 바닥을 조준해 클릭한 뒤 다시 말씀해 주세요."); return; }
                    Vector3 point = destination.Value;
                    LogDecision("MOVE");
                    currentAction = "MOVE";
                    ui.PushVoiceStage(VoiceProcessStage.Completed, text);
                    // 대사를 먼저 출력한 뒤 실제 이동 행동을 시작한다.
                    bool moveDialogueOk = await ShowDialogueBeforeActionAsync(
                        text, response, "네, 그쪽으로 갈게요.", currentAction,
                        CommandFeedbackKind.Accepted, request, cancellation.Token, requestId);
                    if (!moveDialogueOk || !IsCurrent(request)) return;
                    if (activeMove != 0 && activeMoveIsRest) CancelActiveRestMoveIfNeeded();
                    if (activeMove != 0) return;

                    MoveReceipt move = movement.RequestMove(new WorldPoint(point.x, point.y, point.z));
                    if (!move.Accepted) { badge = StaffMoveBadge.Failed; UpdateHud(); Fail(CommandFeedbackKind.SystemOrMoveError, "이동 요청 거절: " + move.RejectReason); return; }
                    isEmployeeResting = false;
                    activeMoveIsRest = false;
                    activeMoveIsClean = false;
                    activeCleanSpillId = -1;
                    ResetContinuousCleaningState();
                    activeMove = move.RequestId;
                    lastArrivedMove = 0;
                    activeMoveIsRestock = false;
                    activeRestockTarget = null;
                    activeWorkRole = StaffWorkRole.Idle;
                    activeMoveAction = EmployeeAction.ACCEPT_NORMAL;
                    activeWork = null;
                    badge = StaffMoveBadge.Moving;
                    UpdateHud();
                    Debug.Log("[VoiceIntegration] 직원이 클릭한 위치로 이동합니다.");
                    return;
                }
                if (!TryGetWorkAction(intent, out EmployeeAction workAction))
                { Fail(CommandFeedbackKind.RecognitionFailed, "업무를 이해하지 못했습니다. 다시 말씀해 주세요."); return; }
                if (workAction == EmployeeAction.RESTOCK && !IsRestockTarget(taskTarget))
                { Fail(CommandFeedbackKind.Info, "어떤 상품 구역을 진열할지 다시 말씀해 주세요."); return; }
                if (workAction == EmployeeAction.HANDLE_EVENT && !IsEventTarget(taskTarget))
                { Fail(CommandFeedbackKind.Info, "어떤 매장 이벤트인지 다시 말씀해 주세요."); return; }
                if (workAction != EmployeeAction.RESTOCK && workAction != EmployeeAction.HANDLE_EVENT && taskTarget != "DEFAULT")
                { Fail(CommandFeedbackKind.Info, "해당 업무의 대상은 아직 지정할 수 없습니다. 다시 말씀해 주세요."); return; }
                int targetCleanSpillId = -1;
                Vector3? resolvedSpillPosition = null;
                bool emptyDiningBin = workAction == EmployeeAction.CLEAN && diningWasteBin != null &&
                    (namedDiningBin || diningWasteBin.IsOverflowing);
                if (emptyDiningBin && diningWasteBin.WrapperCount == 0)
                { Fail(CommandFeedbackKind.Info, "쓰레기통이 이미 비어 있습니다."); return; }

                Transform workDestination = emptyDiningBin
                    ? diningWasteBin.ServicePosition
                    : GetWorkDestination(workAction, taskTarget);
                if (workAction == EmployeeAction.HANDLE_EVENT)
                {
                    var integratedEvent = GetComponent<IntegratedNpcSession>();
                    string notActiveMsg = null;
                    if (integratedEvent != null &&
                        integratedEvent.TryResolveClassifiedEvent(
                            taskTarget,
                            employee.transform.position,
                            out Vector3 eventPos,
                            out int eventActionId,
                            out notActiveMsg))
                    {
                        resolvedSpillPosition = eventPos;
                        targetCleanSpillId = eventActionId;
                    }
                    else
                    {
                        string fallbackLine = !string.IsNullOrEmpty(notActiveMsg) ? notActiveMsg : "현재 처리할 돌발 이벤트가 없습니다.";
                        if (ApplyConversationToneAndCheckOverflow(tone, isInsult)) return;
                        LogDecision("EVENT_IDLE");
                        ui.PushVoiceStage(VoiceProcessStage.Completed, text);
                        var notActiveDecision = new EmployeeDecision("EVENT", taskTarget, toneName, "NONE");
                        StartDialogueRequest(text, notActiveDecision, fallbackLine, currentAction, CommandFeedbackKind.Info, request, 0, requestId);
                        return;
                    }
                }
                else if (workAction == EmployeeAction.CLEAN && !emptyDiningBin)
                {
                    var integratedClean = GetComponent<IntegratedNpcSession>();
                    if (integratedClean != null)
                    {
                        if (integratedClean.TryGetNearestCleanTarget(employee.transform.position, out Vector3 spillPos, out int spillId))
                        {
                            resolvedSpillPosition = spillPos;
                            targetCleanSpillId = spillId;
                        }
                        else if (diningWasteBin != null && diningWasteBin.WrapperCount > 0 && diningWasteBin.ServicePosition != null)
                        {
                            emptyDiningBin = true;
                            workDestination = diningWasteBin.ServicePosition;
                        }
                        else
                        {
                            Fail(CommandFeedbackKind.Info, "현재 바닥이 깨끗합니다. 청소할 오염이 없습니다.");
                            return;
                        }
                    }
                    else if (workDestination == null)
                    {
                        Fail(CommandFeedbackKind.SystemOrMoveError, WorkDescription(workAction, taskTarget) + " 임시 목적지가 설정되지 않았습니다.");
                        return;
                    }
                }
                else if (workAction != EmployeeAction.CASHIER && workDestination == null)
                { Fail(CommandFeedbackKind.SystemOrMoveError, WorkDescription(workAction, taskTarget) + " 임시 목적지가 설정되지 않았습니다."); return; }
                // The API proposal uses the earlier state snapshot; the final
                // team-weighted selection uses stress after applying this command.
                if (ApplyCommandStressAndCheckOverflow(tone, ToStoreCommandIntent(workAction), MapToStaffWorkRole(workAction), isInsult))
                {
                    return;
                }
                if (activeMove != 0 && activeMoveIsRest) CancelActiveRestMoveIfNeeded();
                if (activeMove != 0 && workAction == EmployeeAction.HANDLE_EVENT)
                {
                    movement.Cancel(activeMove);
                    activeMove = 0;
                }
                if (activeMove != 0 || diningBinWork == DiningBinWork.Cleaning)
                { Fail(CommandFeedbackKind.Info, "직원이 이미 작업 중입니다. 먼저 취소해 주세요."); return; }
                EmployeeAction action = SelectTeamReaction(personality, proposal, random.NextDouble());
                LogDecision(action.ToString());
                var confirmed = new EmployeeDecision(intent, taskTarget, toneName, action.ToString());
                currentAction = action.ToString();
                ui.PushVoiceStage(VoiceProcessStage.Completed, text);
                Debug.Log("[VoiceIntegration] intent=" + intent + " | target=" + taskTarget + " | proposal=" + proposal + " | action=" + action);
                if (action == EmployeeAction.SLACK_OFF || action == EmployeeAction.REFUSE_EMOTION)
                {
                    // 거절/태만 대사를 먼저 출력한 뒤 상태를 반영한다.
                    bool refuseDialogueOk = await ShowDialogueBeforeActionAsync(
                        text, confirmed, FallbackDialogue(action), currentAction,
                        CommandFeedbackKind.RefusedByEmotion, request, cancellation.Token, requestId);
                    if (!refuseDialogueOk || !IsCurrent(request)) return;
                    activeWorkRole = StaffWorkRole.Idle;
                    badge = StaffMoveBadge.Idle;
                    if (action == EmployeeAction.REFUSE_EMOTION)
                    {
                        isEmployeeResting = false;
                        ui.RecordAngerRefusal();
                        StartAngerReaction();
                    }
                    else
                    {
                        isEmployeeResting = true;
                    }
                    UpdateHud();
                    return;
                }

                // 대사를 먼저 출력한 뒤 실제 업무 이동/행동을 시작한다.
                bool workDialogueOk = namedDiningBin || await ShowDialogueBeforeActionAsync(
                    text, confirmed, FallbackDialogue(action), currentAction,
                    CommandFeedbackKind.Accepted, request, cancellation.Token, requestId);
                if (!workDialogueOk || !IsCurrent(request)) return;
                if (activeMove != 0 && activeMoveIsRest) CancelActiveRestMoveIfNeeded();
                if (activeMove != 0 && workAction == EmployeeAction.HANDLE_EVENT)
                {
                    movement.Cancel(activeMove);
                    activeMove = 0;
                }
                if (activeMove != 0) return;

                // 6일차 방화범 신고(CALL_POLICE, 60000): 알바가 이동하지 않고 제자리에서 휴대폰으로 112 신고 모션 실행 -> 경찰 출동·검거 인계
                if (workAction == EmployeeAction.HANDLE_EVENT && targetCleanSpillId == 60000)
                {
                    var integratedCall = GetComponent<IntegratedNpcSession>();
                    if (integratedCall != null)
                    {
                        isEmployeeResting = false;
                        activeMoveIsRest = false;
                        activeMoveIsClean = false;
                        activeCleanSpillId = -1;
                        ResetContinuousCleaningState();
                        activeMoveIsRestock = false;
                        diningBinWork = DiningBinWork.None;

                        if (employee != null && integratedCall.TryGetActiveArsonistPosition(out Vector3 arsonistPos))
                        {
                            Vector3 lookDir = arsonistPos - employee.transform.position;
                            lookDir.y = 0f;
                            if (lookDir.sqrMagnitude > 0.01f)
                            {
                                employee.transform.rotation = Quaternion.LookRotation(lookDir.normalized, Vector3.up);
                            }
                        }

                        PlayEmployeeEventActionMotion(60000, integratedCall);
                        Vector3 reportPos = employee != null ? employee.transform.position : Vector3.zero;
                        bool reported = integratedCall.TryCompleteClean(60000, reportPos, out _);
                        activeWorkRole = StaffWorkRole.Idle;
                        badge = StaffMoveBadge.Idle;
                        UpdateHud();
                        if (!reported)
                        {
                            ClearEmployeePhoneProp();
                            employeeAnimation?.ClearEvent();
                            Feedback(CommandFeedbackKind.Info, "이미 112 신고가 접수되었거나 방화범이 없습니다.");
                            return;
                        }
                        Debug.Log("[VoiceIntegration] 직원이 현재 자리에서 휴대폰으로 112 경찰 신고를 완료했습니다.");
                        if (ApplyTaskCompletionStressAndFatigue(StaffWorkRole.Other)) return;
                        return;
                    }
                }

                Vector3 position = workAction == EmployeeAction.CASHIER
                    ? new Vector3(-6.155f, 0f, -3.1f)
                    : ((workAction == EmployeeAction.CLEAN || workAction == EmployeeAction.HANDLE_EVENT) && resolvedSpillPosition.HasValue
                        ? resolvedSpillPosition.Value
                        : workDestination.position);
                MoveReceipt receipt = movement.RequestMove(new WorldPoint(position.x, position.y, position.z));
                if (!receipt.Accepted)
                { badge = StaffMoveBadge.Failed; UpdateHud(); Fail(CommandFeedbackKind.SystemOrMoveError, "이동 요청 거절: " + receipt.RejectReason); return; }
                isEmployeeResting = false;
                activeMoveIsRest = false;
                activeMoveIsClean = (workAction == EmployeeAction.CLEAN || workAction == EmployeeAction.HANDLE_EVENT) && targetCleanSpillId >= 0;
                activeCleanSpillId = activeMoveIsClean ? targetCleanSpillId : -1;
                autoContinueCleaning = workAction == EmployeeAction.CLEAN && !emptyDiningBin && targetCleanSpillId >= 0;
                pendingContinueCleanAfterEvent = false;
                lastCompletedCleanSpillId = -1;
                consecutiveCleanSpotsDone = 0;
                activeMove = receipt.RequestId;
                lastArrivedMove = 0;
                activeMoveIsRestock = workAction == EmployeeAction.RESTOCK;
                diningBinWork = emptyDiningBin ? DiningBinWork.Walking : DiningBinWork.None;
                activeRestockTarget = activeMoveIsRestock ? taskTarget : null;
                activeRestockPlacement = null;
                activeWorkRole = MapToStaffWorkRole(workAction);
                activeMoveAction = action;
                activeWork = emptyDiningBin ? "쓰레기통 비우기" : WorkDescription(workAction, taskTarget);
                badge = StaffMoveBadge.Moving;
                UpdateHud();
                Debug.Log("[VoiceIntegration] 직원이 " + activeWork + " 목적지로 이동합니다. 행동: " + action + ".");
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { if (IsCurrent(request)) Fail(CommandFeedbackKind.SystemOrMoveError, "명령 처리 실패: " + ex.Message); }
            finally
            {
                if (ReferenceEquals(decisionCancellation, cancellation)) { decisionCancellation = null; inferenceInFlight = false; }
                cancellation.Dispose();
                if (IsCurrent(request)) processing = false;
            }
        }

        private void StartConversationDialogue(string command, string intent, string tone, string fallback, int request, string classifyId)
        {
            var confirmed = new EmployeeDecision(intent, "NONE", tone, "NONE");
            StartDialogueRequest(command, confirmed, fallback, currentAction, CommandFeedbackKind.Info, request, 0, classifyId);
        }

        private void StartDialogueRequest(string command, EmployeeDecision decision, string fallback, string actionLabel,
            CommandFeedbackKind kind, int request, long moveId, string classifyId)
        {
            CancelDialogue();
            var cancellation = new CancellationTokenSource();
            dialogueCancellation = cancellation;
            _ = ShowDialogue(command, decision, fallback, actionLabel, kind, request, moveId, cancellation, classifyId);
        }

        private void CancelDialogue()
        {
            var previous = dialogueCancellation;
            dialogueCancellation = null;
            previous?.Cancel();
        }

        private async Task<bool> ShowDialogueBeforeActionAsync(
            string command,
            EmployeeDecision decision,
            string fallback,
            string actionLabel,
            CommandFeedbackKind kind,
            int request,
            CancellationToken token,
            string classifyId)
        {
            CancelDialogue();
            string line = fallback;
            bool generated = false;
            if (aiService != null)
            {
                string dialogueId = Guid.NewGuid().ToString("D");
                var dialogueTimer = Stopwatch.StartNew();
                try
                {
                    var snapshot = new EmployeeAiRequest(dialogueId, command, personality, activeWorkRole, activeMove != 0, decision);
                    string response = await aiService.DialogueAsync(snapshot, token);
                    if (!IsCurrent(request)) return false;
                    if (TryNormalizeDialogue(response, out string normalized)) { line = normalized; generated = true; }
                }
                catch (OperationCanceledException) { return false; }
                catch (Exception ex) { Debug.LogWarning("[VoiceIntegration] 대사 생성 실패: " + ex.Message); }
                finally
                {
                    Debug.Log("[VoiceIntegration] timing requestId=" + dialogueId + " classifyId=" + classifyId +
                        " dialogue_rtt_ms=" + dialogueTimer.ElapsedMilliseconds);
                }
            }

            if (token.IsCancellationRequested || !IsCurrent(request)) return false;
            while (recording || transcriptionInFlight)
            {
                await Task.Yield();
                if (token.IsCancellationRequested || !IsCurrent(request)) return false;
            }

            string speaker = string.IsNullOrWhiteSpace(personality.employeeName) ? "직원" : personality.employeeName;
            Debug.Log("[VoiceIntegration] 직원 대사 (" + (generated ? "중계" : "기본") + ")" +
                (enableVoiceDiagnostics ? " " + speaker + ": " + line : ""));
            ui.PushCommandFeedback(new VoiceCommandFeedback(kind, command, actionLabel, speaker + ": \"" + line + "\"", line));
            return true;
        }

        private async Task ShowDialogue(string command, EmployeeDecision decision, string fallback, string actionLabel,
            CommandFeedbackKind kind, int request, long moveId, CancellationTokenSource cancellation, string classifyId)
        {
            try
            {
                string line = fallback;
                bool generated = false;
                if (aiService != null)
                {
                    string dialogueId = Guid.NewGuid().ToString("D");
                    var dialogueTimer = Stopwatch.StartNew();
                    try
                    {
                        var snapshot = new EmployeeAiRequest(dialogueId, command, personality, activeWorkRole, activeMove != 0, decision);
                        string response = await aiService.DialogueAsync(snapshot, cancellation.Token);
                        if (!IsCurrent(request)) return;
                        if (TryNormalizeDialogue(response, out string normalized)) { line = normalized; generated = true; }
                    }
                    catch (OperationCanceledException) { return; }
                    catch (Exception ex) { Debug.LogWarning("[VoiceIntegration] 대사 생성 실패: " + ex.Message); }
                    finally
                    {
                        Debug.Log("[VoiceIntegration] timing requestId=" + dialogueId + " classifyId=" + classifyId +
                            " dialogue_rtt_ms=" + dialogueTimer.ElapsedMilliseconds);
                    }
                }
                if (cancellation.IsCancellationRequested || !IsCurrent(request)) return;
                // Do not show an old line after a new utterance or a cancelled/failed move.
                if (recording || transcriptionInFlight || (moveId != 0 && activeMove != moveId && lastArrivedMove != moveId)) return;
                string speaker = string.IsNullOrWhiteSpace(personality.employeeName) ? "직원" : personality.employeeName;
                Debug.Log("[VoiceIntegration] 직원 대사 (" + (generated ? "중계" : "기본") + ")" +
                    (enableVoiceDiagnostics ? " " + speaker + ": " + line : ""));
                ui.PushCommandFeedback(new VoiceCommandFeedback(kind, command, actionLabel, speaker + ": \"" + line + "\"", line));
            }
            finally
            {
                if (ReferenceEquals(dialogueCancellation, cancellation)) dialogueCancellation = null;
                cancellation.Dispose();
            }
        }

        public static bool TryNormalizeDialogue(string value, out string line)
        {
            line = "";
            if (string.IsNullOrWhiteSpace(value) || value.Length > 120 || Regex.IsMatch(value, @"[\p{Cc}\p{Zl}\p{Zp}]")) return false;
            string candidate = value.Trim().Trim('"', '\'', '“', '”', '‘', '’').Trim();
            if (candidate.Length == 0 ||
                candidate.Contains("<") || candidate.Contains(">") || candidate.Contains("```") || !Regex.IsMatch(candidate, "[가-힣]")) return false;
            line = candidate;
            return true;
        }

        private static string FallbackDialogue(EmployeeAction action)
        {
            switch (action)
            {
                case EmployeeAction.RESTOCK: return "네, 진열할게요.";
                case EmployeeAction.CLEAN: return "네, 청소할게요.";
                case EmployeeAction.HANDLE_PAYMENT: return "네, 계산할게요.";
                case EmployeeAction.CASHIER: return "네, 계산대를 맡을게요.";
                case EmployeeAction.HANDLE_EVENT: return "네, 바로 처리할게요.";
                case EmployeeAction.ACCEPT_NORMAL: return "네, 할게요.";
                case EmployeeAction.ACCEPT_COMPLAIN: return "하기 싫지만 할게요.";
                case EmployeeAction.MISTAKE: return "네, 해볼게요.";
                case EmployeeAction.SLACK_OFF: return "조금 쉬었다 할래요.";
                case EmployeeAction.REFUSE_EMOTION: return "지금은 못 하겠어요.";
                case EmployeeAction.IGNORE_COMMAND: return "지금은 못 들은 척할래요.";
                case EmployeeAction.COMPLAIN: return "지금은 하기 싫어요.";
                case EmployeeAction.REST: return "잠깐 쉬고 싶어요.";
                default: return "잠시만요.";
            }
        }

        private static string NormalizeCommand(string text, string employeeName = "민수")
        {
            if (string.IsNullOrWhiteSpace(text)) return "";
            string normalized = Regex.Replace(text, @"[\s,.!?，。！？]", "");
            string fullName = (employeeName ?? "").Trim();
            if (fullName.Length == 0) return normalized;
            string givenName = fullName.Length == 3 ? fullName.Substring(1) : fullName;
            string names = fullName == "민수" ? "김민수|민수" : Regex.Escape(fullName) + "|" + Regex.Escape(givenName);
            return Regex.Replace(normalized, @"^(?:" + names + @")(?:야|아|님|씨)?", "");
        }

        private static bool IsDiningBinCommand(string text, string employeeName) =>
            Regex.IsMatch(NormalizeCommand(text, employeeName),
                @"^(?:취식)?쓰레기통(?:주변)?(?:을|를)?(?:비워|비워줘|비워주세요|비우고와|비우고와줘|청소해|청소해줘|청소해주세요)$");

        public static bool TryParseCombinedCommand(string response, out string intent, out string target,
            out string tone, out EmployeeAction proposal)
        {
            intent = target = tone = "";
            proposal = default;
            if (string.IsNullOrWhiteSpace(response)) return false;
            string[] parts = response.Trim().Split('|');
            if (parts.Length != 4) return false;
            intent = parts[0].Trim(); target = parts[1].Trim(); tone = parts[2].Trim();
            return TryValidateDecision(intent, target, tone, parts[3].Trim(), out proposal);
        }

        internal static bool TryValidateDecision(string intent, string target, string tone, string reaction, out EmployeeAction proposal)
        {
            proposal = default;
            if (!TryMapTone(tone, out _)) return false;
            if (intent == "RESTOCK" || intent == "CLEAN" || intent == "CASHIER" || intent == "EVENT")
            {
                if (intent == "RESTOCK" && !IsRestockTarget(target)) return false;
                if (intent == "EVENT" && !IsEventTarget(target)) return false;
                if ((intent == "CLEAN" || intent == "CASHIER") && target != "DEFAULT") return false;
                return Enum.TryParse(reaction, false, out proposal) && string.Equals(reaction, proposal.ToString(), StringComparison.Ordinal) &&
                    (proposal == EmployeeAction.ACCEPT_NORMAL || proposal == EmployeeAction.ACCEPT_COMPLAIN ||
                     proposal == EmployeeAction.SLACK_OFF || proposal == EmployeeAction.REFUSE_EMOTION);
            }
            if (intent == "MOVE") return target == "CLICKED" && reaction == "NONE";
            return (intent == "CANCEL" || intent == "TALK" || intent == "CLARIFY" || intent == "UNSUPPORTED") &&
                target == "NONE" && reaction == "NONE";
        }

        public static bool TryMapTone(string value, out UtteranceTone tone)
        {
            switch (value)
            {
                case "NEUTRAL": tone = UtteranceTone.Neutral; return true;
                case "PRAISE":
                case "APOLOGY": tone = UtteranceTone.PoliteOrPraise; return true;
                case "URGENT":
                case "INSULT": tone = UtteranceTone.HarshOrNagging; return true;
                default: tone = default; return false;
            }
        }

        public static bool IsVagueCommand(string text)
            => IsVagueCommand(text, "민수");

        public static bool IsVagueCommand(string text, string employeeName)
        {
            string value = NormalizeCommand(text, employeeName);
            return Regex.IsMatch(value, @"^(저것|그것|이것|저거|그거|이거)(좀)?(해|해줘|해봐|부탁해)$");
        }

        public static bool IsUnspecifiedRestockCommand(string text, string employeeName)
        {
            string value = NormalizeCommand(text, employeeName);
            return Regex.IsMatch(value, @"^(?:진열(?:을|를)?(?:좀)?(?:해|해줘|해라|해요|해줘요|해주세요|하세요|부탁해|부탁해요)?|재고(?:를|좀)?(?:채워|채워줘|채워요|채워주세요|보충해|보충해줘))$");
        }

        public static bool IsGenericRestockRequest(string text, string employeeName = "민수")
        {
            if (HasNegation(text) || IsMixedCommand(text)) return false;
            string value = NormalizeCommand(text, employeeName);
            if (string.IsNullOrEmpty(value) || value.Contains("버려") || value.Contains("폐기")) return false;
            if (IsUnspecifiedRestockCommand(text, employeeName)) return true;
            return Regex.IsMatch(value, @"^(?:(?:빈곳|빈매대|매대|선반|부족한거|진열대|재고|진열)(?:을|를|좀|들)?)(?:확인해서|찾아서|봐서)?(?:진열|보충|정리|채워|채우기)(?:해|해줘|해라|해요|해줘요|해주세요|하세요|줘|줘요|주세요|부탁해|부탁해요)?$");
        }

        public static bool IsMixedCommand(string text)
        {
            if (IsRestCommand(text, "민수")) return false;
            string value = NormalizeCommand(text);
            return Regex.IsMatch(value, @"(말고|그만하고|멈추고|취소하고|중지하고|한뒤|하고나서|그리고|그다음|끝나면|가고)");
        }

        public static bool IsRestCommand(string text, string employeeName = "민수")
        {
            if (HasNegation(text)) return false;
            string value = NormalizeCommand(text, employeeName);
            // The scene has one employee: unfamiliar vocatives still address them.
            value = Regex.Replace(value, @"^[가-힣]{2,4}(?:야|아|님|씨)(?=(?:이제)?(?:그만하고|저기|거기|여기|저쪽|들어가|가서|쉬|휴식|잠깐|좀))", "");
            if (Regex.IsMatch(value, @"(?:채우고|진열하고|청소하고|계산하고|다음에|하고나서|한뒤)")) return false;
            return Regex.IsMatch(value, @"^(?:이제)?(?:(?:그만하고)|(?:(?:저기|거기|여기|저쪽|이쪽|그쪽|제자리|자기자리)(?:로|으로)?(?:들어가)?가?서?)|(?:들어가서))?(?:잠깐만?|조금|좀)?(?:쉬어(?:라|요|줘|줘요|주세요)?|쉬세요|쉬러가(?:요|라|자)?|쉬고(?:있어|와)(?:요)?|쉬다와(?:요)?|휴식(?:해(?:라|요|줘|줘요|주세요)?|하세요|취해(?:요|줘)?|하러가(?:요|라|자)?|좀해(?:줘|요)?)?)$");
        }

        public static bool HasNegation(string text)
        {
            string value = NormalizeCommand(text);
            return Regex.IsMatch(value, @"(하지마|하지말|하지않|하지는마|가지마|가지말|지마|지말|지않|안해|안돼|금지)");
        }

        public static bool IsCancelCommand(string text)
            => IsCancelCommand(text, "민수");

        public static bool IsCancelCommand(string text, string employeeName)
        {
            string value = NormalizeCommand(text, employeeName);
            // Any vocative addresses the sole employee, including an unfamiliar name or insult.
            value = Regex.Replace(value, @"^[가-힣]{2,4}(?:야|아|님|씨)(?=(?:이제)?(?:진열|재고|청소|계산|캐셔|이동|작업|업무|그만|멈춰|멈추|중지|취소|하지마|하지말|가지마|됐어))", "");
            if (value.Contains("취소하지마") || value.Contains("멈추지마") || value.Contains("중지하지마")) return false;
            return Regex.IsMatch(value, @"^(?:이제)?(?:(?:진열|재고|청소|계산|캐셔|이동|작업|업무)(?:을|를)?(?:은|는)?)?(?:그만|그만해|그만해줘|그만해주세요|그만해요|그만하세요|멈춰|멈춰줘|멈춰요|멈춰주세요|멈추세요|중지|중지해|중지해줘|중지해요|취소|취소해|취소해줘|취소해요|취소해주세요|하지마|하지마요|하지말아줘|하지마세요|가지마|가지마요|가지마세요|이동하지마|됐어)$");
        }

        public static bool IsCustomerGuideCommand(string text, string employeeName = "민수")
        {
            if (HasNegation(text)) return false;
            string value = NormalizeCommand(text, employeeName);
            if (string.IsNullOrEmpty(value)) return false;
            if (value.Contains("담배") || value.Contains("도둑") || value.Contains("방화") ||
                value.Contains("경찰") || value.Contains("신고") || value.Contains("쓰레기") ||
                value.Contains("청소") || value.Contains("계산") || value.Contains("배수구"))
                return false;
            return Regex.IsMatch(value, @"(안내|위치.*알려|어디.*알려|질문.*손님|손님.*응대|손님.*도와|손님.*물어|매대.*알려|알려줘|알려드려)");
        }

        public static bool IsMoveCommand(string text)
        {
            string value = NormalizeCommand(text);
            if (IsCancelCommand(text)) return false;
            return Regex.IsMatch(value, @"^(?:(?:저기|여기|거기|저쪽|이쪽|그쪽)(?:로|으로)?|절로|저리|이리|그리)?(?:가|가줘|가세요|가봐|가봐줘|이동해|이동해줘|이동하세요|움직여|움직여줘)$");
        }

        public static string DescribeAudio(float[] samples, int frequency, int channels)
        {
            if (samples == null || samples.Length == 0 || frequency <= 0 || channels <= 0) return "invalid audio";
            double sumSquares = 0;
            float peak = 0;
            int valid = 0;
            foreach (float sample in samples)
            {
                if (float.IsNaN(sample) || float.IsInfinity(sample)) continue;
                float magnitude = Math.Abs(sample);
                peak = Math.Max(peak, magnitude);
                sumSquares += sample * (double)sample;
                valid++;
            }
            if (valid == 0) return "invalid samples";
            double seconds = samples.Length / (double)(frequency * channels);
            double rms = Math.Sqrt(sumSquares / valid);
            return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "duration={0:F2}s rate={1}Hz channels={2} rms={3:F4} peak={4:F4}", seconds, frequency, channels, rms, peak);
        }

        // Boost a quiet recording without clipping; never modify the microphone's input buffer.
        public static bool TryPrepareAudio(float[] samples, out float[] prepared, out float gain)
        {
            prepared = null;
            gain = 1f;
            if (samples == null || samples.Length == 0) return false;
            double sum = 0;
            float peak = 0;
            foreach (float sample in samples)
            {
                if (float.IsNaN(sample) || float.IsInfinity(sample)) return false;
                sum += sample * (double)sample;
                peak = Math.Max(peak, Math.Abs(sample));
            }
            double rms = Math.Sqrt(sum / samples.Length);
            if (rms < 0.0002 || peak <= 0) return false;
            gain = (float)Math.Max(1.0, Math.Min(20.0, Math.Min(0.03 / rms, 0.95 / peak)));
            if (gain <= 1.001f) { prepared = samples; gain = 1f; return true; }
            prepared = new float[samples.Length];
            for (int i = 0; i < samples.Length; i++) prepared[i] = samples[i] * gain;
            return true;
        }

        private static void LogAudioSummary(AudioChunk audio)
        {
            Debug.Log("[VoiceIntegration] 녹음 진단: " + DescribeAudio(audio.Data, audio.Frequency, audio.Channels));
        }

        private async Task CompareDiagnosticTranscriptions()
        {
            if (recording || processing || transcriptionInFlight || inferenceInFlight)
            { Feedback(CommandFeedbackKind.Info, "현재 작업이 끝난 뒤 인식을 비교해 주세요."); return; }
            if (diagnosticAudio == null || whisper == null || !whisper.IsLoaded)
            { Feedback(CommandFeedbackKind.Info, "진단 녹음 또는 음성 모델이 준비되지 않았습니다."); return; }
            if (!TryPrepareAudio(diagnosticAudio, out float[] boosted, out float gain))
            { Feedback(CommandFeedbackKind.Info, "입력이 너무 작거나 잘못되어 보정 전후를 비교할 수 없습니다."); return; }
            int request = generation;
            processing = true;
            transcriptionInFlight = true;
            Feedback(CommandFeedbackKind.Info, "동일한 녹음의 원본과 보정본을 비교합니다. Console을 확인해 주세요.");
            try
            {
                var timer = System.Diagnostics.Stopwatch.StartNew();
                WhisperResult raw = await whisper.GetTextAsync(diagnosticAudio, diagnosticFrequency, diagnosticChannels);
                timer.Stop();
                if (!IsCurrent(request)) return;
                Debug.Log("[VoiceIntegration] 진단 인식 원본: " + (raw?.Result ?? "<인식 결과 없음>") + " | elapsed_ms=" + timer.ElapsedMilliseconds);
                timer.Restart();
                WhisperResult adjusted = await whisper.GetTextAsync(boosted, diagnosticFrequency, diagnosticChannels);
                timer.Stop();
                if (!IsCurrent(request)) return;
                Debug.Log("[VoiceIntegration] 진단 인식 보정본: " + (adjusted?.Result ?? "<인식 결과 없음>") + " | gain=" + gain.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + " | elapsed_ms=" + timer.ElapsedMilliseconds);
                Feedback(CommandFeedbackKind.Info, "인식 비교 완료. Console의 원본·보정본 결과를 확인해 주세요.");
            }
            catch (Exception ex) { if (IsCurrent(request)) Feedback(CommandFeedbackKind.SystemOrMoveError, "인식 비교 실패: " + ex.Message); }
            finally { transcriptionInFlight = false; if (IsCurrent(request)) processing = false; }
        }

        private string BuildWhisperVocabulary()
        {
            string vocabulary = (whisperVocabulary ?? "").Trim();
            string employeeName = personality?.employeeName?.Trim();
            if (!string.IsNullOrEmpty(employeeName))
                vocabulary = string.IsNullOrEmpty(vocabulary) ? employeeName : vocabulary + ", " + employeeName;
            return vocabulary;
        }

        private async Task CompareVocabularyTranscriptions()
        {
            if (recording || processing || transcriptionInFlight || inferenceInFlight)
            { Feedback(CommandFeedbackKind.Info, "현재 작업이 끝난 뒤 단어 문맥을 비교해 주세요."); return; }
            if (diagnosticAudio == null || whisper == null || !whisper.IsLoaded)
            { Feedback(CommandFeedbackKind.Info, "진단 녹음 또는 음성 모델이 준비되지 않았습니다."); return; }
            if (!TryPrepareAudio(diagnosticAudio, out float[] prepared, out float gain))
            { Feedback(CommandFeedbackKind.Info, "입력이 너무 작거나 잘못되어 인식을 비교할 수 없습니다."); return; }
            if (!boostQuietInput) { prepared = diagnosticAudio; gain = 1f; }
            string vocabulary = BuildWhisperVocabulary();
            if (string.IsNullOrWhiteSpace(vocabulary))
            { Feedback(CommandFeedbackKind.Info, "비교할 단어 문맥이 비어 있습니다."); return; }
            int request = generation;
            processing = true;
            transcriptionInFlight = true;
            Feedback(CommandFeedbackKind.Info, "동일한 녹음으로 단어 문맥 적용 전후를 비교합니다. Console을 확인해 주세요.");
            try
            {
                whisper.initialPrompt = "";
                var timer = System.Diagnostics.Stopwatch.StartNew();
                WhisperResult without = await whisper.GetTextAsync(prepared, diagnosticFrequency, diagnosticChannels);
                timer.Stop();
                if (!IsCurrent(request)) return;
                Debug.Log("[VoiceIntegration] 단어 문맥 없음: " + (without?.Result ?? "<인식 결과 없음>") + " | elapsed_ms=" + timer.ElapsedMilliseconds);
                whisper.initialPrompt = vocabulary;
                timer.Restart();
                WhisperResult with = await whisper.GetTextAsync(prepared, diagnosticFrequency, diagnosticChannels);
                timer.Stop();
                if (!IsCurrent(request)) return;
                Debug.Log("[VoiceIntegration] 단어 문맥 적용: " + (with?.Result ?? "<인식 결과 없음>") + " | context=" + vocabulary + " | gain=" + gain.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + " | elapsed_ms=" + timer.ElapsedMilliseconds);
                Feedback(CommandFeedbackKind.Info, "단어 문맥 비교 완료. Console에서 두 결과를 확인해 주세요.");
            }
            catch (Exception ex) { if (IsCurrent(request)) Feedback(CommandFeedbackKind.SystemOrMoveError, "단어 문맥 비교 실패: " + ex.Message); }
            finally
            {
                if (whisper != null) whisper.initialPrompt = useWhisperVocabulary ? BuildWhisperVocabulary() : "";
                transcriptionInFlight = false;
                if (IsCurrent(request)) processing = false;
            }
        }

        public static bool IsReaction(EmployeeAction action) => action == EmployeeAction.ACCEPT_NORMAL ||
            action == EmployeeAction.ACCEPT_COMPLAIN || action == EmployeeAction.MISTAKE ||
            action == EmployeeAction.SLACK_OFF || action == EmployeeAction.REFUSE_EMOTION;

        // Adapter connected with OpenSourceTeam6.UI.Core.StressRules archetype & stress band weights.
        public static EmployeeAction SelectTeamReaction(EmployeePersonality employee, EmployeeAction proposal, double sample)
        {
            if (employee == null) throw new ArgumentNullException(nameof(employee));
            if (!IsReaction(proposal)) throw new ArgumentException("Invalid reaction proposal.", nameof(proposal));
            if (double.IsNaN(sample) || sample < 0 || sample >= 1) throw new ArgumentOutOfRangeException(nameof(sample));
            int stress = Math.Max(0, Math.Min(100, employee.stress));
            double diligenceOffset = (Math.Clamp(employee.diligence, 0, 100) - 70) * 0.25;
            double lazinessOffset = (Math.Clamp(employee.laziness, 0, 100) - 20) * 0.20 +
                                    Math.Max(0, Math.Clamp(employee.fatigue, 0, 100) - 15) * 0.08;
            double loyaltyRefuseOffset = (70 - Math.Clamp(employee.loyalty, 0, 100)) * 0.22;
            // Mistakes remain in the action enum but are disabled for this demo. The remaining
            // weights are sampled relative to their total, which renormalizes each stress band.
            double[] weights = stress < 40 ? new double[] { 85, 10, 0, 2, 0 } :
                stress < 70 ? new double[] { 35, 40, 0, 10, 5 } :
                stress < 90 ? new double[] { 10, 25, 0, 20, 25 } :
                              new double[] { 0, 10, 0, 20, 55 };
            if (stress < 90) weights[0] = Math.Max(1.0, weights[0] + diligenceOffset);
            weights[3] = Math.Max(0.5, weights[3] + lazinessOffset);
            if (stress >= 40) weights[4] = Math.Max(1.0, weights[4] + loyaltyRefuseOffset);
            if (employee.archetype == EmployeeArchetype.DiligentStandard) weights[0] *= 1.15;
            if (employee.archetype == EmployeeArchetype.LazyComplainer) weights[3] *= 1.8;
            if (employee.archetype == EmployeeArchetype.LiteralRigid) { weights[0] *= 1.2; weights[3] *= 0.5; }
            EmployeeAction[] reactions = { EmployeeAction.ACCEPT_NORMAL, EmployeeAction.ACCEPT_COMPLAIN,
                EmployeeAction.MISTAKE, EmployeeAction.SLACK_OFF, EmployeeAction.REFUSE_EMOTION };
            double total = 0;
            for (int i = 0; i < reactions.Length; i++)
            {
                if (reactions[i] == proposal) weights[i] *= 1.25;
                total += weights[i];
            }
            double cursor = sample * total;
            for (int i = 0; i < reactions.Length; i++)
            {
                cursor -= weights[i];
                if (cursor < 0) return reactions[i];
            }
            return reactions[reactions.Length - 1];
        }

        private static StoreCommandIntent ToStoreCommandIntent(EmployeeAction work)
        {
            switch (work)
            {
                case EmployeeAction.HANDLE_PAYMENT:
                case EmployeeAction.CASHIER:
                    return StoreCommandIntent.Checkout;
                case EmployeeAction.RESTOCK:
                case EmployeeAction.CLEAN:
                case EmployeeAction.HANDLE_EVENT:
                    return StoreCommandIntent.Restock;
                default:
                    return StoreCommandIntent.Unsupported;
            }
        }

        private static StaffWorkRole MapToStaffWorkRole(EmployeeAction work)
        {
            switch (work)
            {
                case EmployeeAction.HANDLE_PAYMENT:
                case EmployeeAction.CASHIER:
                    return StaffWorkRole.Checkout;
                case EmployeeAction.RESTOCK:
                    return StaffWorkRole.Restock;
                case EmployeeAction.CLEAN:
                case EmployeeAction.HANDLE_EVENT:
                    return StaffWorkRole.Other;
                default:
                    return StaffWorkRole.Idle;
            }
        }

        public static bool IsRestockAction(EmployeeAction action) => action == EmployeeAction.RESTOCK ||
            action == EmployeeAction.IGNORE_COMMAND || action == EmployeeAction.COMPLAIN || action == EmployeeAction.REST;

        public static bool TryGetWorkAction(string intent, out EmployeeAction action)
        {
            switch (intent)
            {
                case "RESTOCK": action = EmployeeAction.RESTOCK; return true;
                case "CLEAN": action = EmployeeAction.CLEAN; return true;
                case "HANDLE_PAYMENT": action = EmployeeAction.CASHIER; return true; // Compatibility with older callers.
                case "CASHIER": action = EmployeeAction.CASHIER; return true;
                case "EVENT": action = EmployeeAction.HANDLE_EVENT; return true;
                default: action = default; return false;
            }
        }

        private static string WorkName(EmployeeAction work)
        {
            switch (work)
            {
                case EmployeeAction.RESTOCK: return "진열";
                case EmployeeAction.CLEAN: return "청소";
                case EmployeeAction.HANDLE_PAYMENT: return "계산";
                case EmployeeAction.CASHIER: return "캐셔";
                case EmployeeAction.HANDLE_EVENT: return "돌발 이벤트 대응";
                default: return "알 수 없는";
            }
        }

        public static bool IsRestockTarget(string target) => target == "SNACK" || target == "RAMEN" ||
            target == "DAILY_GOODS" || target == "ICE_CREAM" || target == "WALK_IN" || target == "HOT_FOOD";

        public static bool IsEventTarget(string target) => target == "CIGARETTE" || target == "DINING_TRASH" ||
            target == "MESSY_SHELF" || target == "DRAIN_FLOOD" || target == "CATCH_THIEF" ||
            target == "CALL_POLICE" || target == "GUIDE_CUSTOMER";

        private static string WorkDescription(EmployeeAction work, string target)
        {
            if (work == EmployeeAction.HANDLE_EVENT)
            {
                switch (target)
                {
                    case "CIGARETTE": return "담배 응대";
                    case "DINING_TRASH": return "취식 쓰레기 정리";
                    case "MESSY_SHELF": return "매대 난장판 정리";
                    case "DRAIN_FLOOD": return "배수구 물 빼기";
                    case "CATCH_THIEF": return "도둑 검거";
                    case "CALL_POLICE": return "방화범 112 신고";
                    case "GUIDE_CUSTOMER": return "질문 손님 매대 안내";
                    default: return "돌발 이벤트 대응";
                }
            }

            if (work != EmployeeAction.RESTOCK) return WorkName(work);
            switch (target)
            {
                case "SNACK": return "스낵류 진열";
                case "RAMEN": return "라면류 진열";
                case "DAILY_GOODS": return "생필품 진열";
                case "ICE_CREAM": return "아이스크림 진열";
                case "WALK_IN": return "워크인 냉장고 진열";
                case "HOT_FOOD": return "FF·핫바 진열";
                default: return "진열";
            }
        }

        private Transform GetWorkDestination(EmployeeAction work, string target)
        {
            switch (work)
            {
                case EmployeeAction.RESTOCK:
                    switch (target)
                    {
                        case "SNACK": return restockSnackDestination != null ? restockSnackDestination : restockDestination;
                        case "RAMEN": return restockRamenDestination;
                        case "DAILY_GOODS": return restockDailyGoodsDestination;
                        case "ICE_CREAM": return restockIceCreamDestination;
                        case "WALK_IN": return restockWalkInDestination;
                        case "HOT_FOOD": return restockHotFoodDestination;
                        default: return null;
                    }
                case EmployeeAction.CLEAN: return cleanDestination;
                case EmployeeAction.HANDLE_PAYMENT: return paymentDestination;
                case EmployeeAction.CASHIER: return cashierDestination != null ? cashierDestination : paymentDestination;
                default: return null;
            }
        }

        private bool TryApproachRestockShelf()
        {
            if (activeRestockPlacement.HasValue) return false;
            Transform aisle = GetWorkDestination(EmployeeAction.RESTOCK, activeRestockTarget);
            if (aisle == null || !(FindRestockPlacement(activeRestockTarget, aisle.position) is NpcStockPlacement placement))
                return false;

            Vector3 stand = placement.StandPosition;
            if ((stand - employee.transform.position).sqrMagnitude <= 0.16f * 0.16f)
            {
                activeRestockPlacement = placement;
                return false;
            }

            MoveReceipt approach = movement.RequestMove(new WorldPoint(stand.x, stand.y, stand.z));
            if (!approach.Accepted) return false;
            activeRestockPlacement = placement;
            activeMove = approach.RequestId;
            return true;
        }

        private NpcStockPlacement? FindRestockPlacement(string target, Vector3 aislePosition)
        {
            var store = GetComponent<IntegratedNpcSession>();
            if (store == null || !store.TryGetRestockPlacement(target, aislePosition, out NpcStockPlacement placement))
                return null;

            var agent = employee.GetComponent<NavMeshAgent>();
            var path = new NavMeshPath();
            return agent != null && agent.isOnNavMesh && agent.CalculatePath(placement.StandPosition, path) &&
                path.status == NavMeshPathStatus.PathComplete ? placement : null;
        }

        public static bool IsWorkAction(EmployeeAction work, EmployeeAction proposal) =>
            TryGetWorkAction(work.ToString(), out _) && (proposal == work || proposal == EmployeeAction.IGNORE_COMMAND ||
                proposal == EmployeeAction.COMPLAIN || proposal == EmployeeAction.REST);

        public static EmployeeAction SelectRestockAction(EmployeePersonality employee, EmployeeAction proposal, double sample)
            => SelectWorkAction(employee, EmployeeAction.RESTOCK, proposal, sample);

        public static EmployeeAction SelectWorkAction(EmployeePersonality employee, EmployeeAction work, EmployeeAction proposal, double sample)
        {
            if (employee == null) throw new ArgumentNullException(nameof(employee));
            if (!IsWorkAction(work, proposal)) throw new ArgumentException("Invalid work or behavior proposal.", nameof(proposal));
            if (double.IsNaN(sample) || sample < 0 || sample >= 1) throw new ArgumentOutOfRangeException(nameof(sample));
            double diligence = Math.Max(0, Math.Min(100, employee.diligence));
            double laziness = Math.Max(0, Math.Min(100, employee.laziness));
            double fatigue = Math.Max(0, Math.Min(100, employee.fatigue));
            double stress = Math.Max(0, Math.Min(100, employee.stress));
            double loyalty = Math.Max(0, Math.Min(100, employee.loyalty));
            EmployeeAction[] actions = { work, EmployeeAction.IGNORE_COMMAND, EmployeeAction.COMPLAIN, EmployeeAction.REST };
            double[] weights = { Math.Max(10, 90 + diligence * .2 - stress * .1 - fatigue * .1), 1 + laziness * .3 + fatigue * .06,
                1 + stress * .3 + (100 - loyalty) * .04, 1 + fatigue * .3 };
            double total = 0;
            for (int i = 0; i < actions.Length; i++) { if (actions[i] == proposal) weights[i] *= 1.25; total += weights[i]; }
            double cursor = sample * total;
            for (int i = 0; i < actions.Length; i++) { cursor -= weights[i]; if (cursor < 0) return actions[i]; }
            return actions[actions.Length - 1];
        }

        private void OnMovementFinished(MoveOutcome outcome)
        {
            if (outcome.RequestId != activeMove) return;
            if (activeMoveIsRestock && outcome.Status == MoveState.Arrived && TryApproachRestockShelf()) return;
            activeMove = 0;
            lastArrivedMove = outcome.Status == MoveState.Arrived ? outcome.RequestId : 0;
            string finishedWork = activeWork;
            EmployeeAction finishedAction = activeMoveAction;
            bool finishedRestock = activeMoveIsRestock;
            bool finishedRest = activeMoveIsRest;
            bool finishedClean = activeMoveIsClean;
            int finishedCleanSpillId = activeCleanSpillId;
            bool finishedDiningBin = diningBinWork == DiningBinWork.Walking;
            string finishedTarget = activeRestockTarget;
            NpcStockPlacement? placement = activeRestockPlacement;
            activeMoveIsRestock = false;
            activeMoveIsRest = false;
            activeMoveIsClean = false;
            activeCleanSpillId = -1;
            diningBinWork = DiningBinWork.None;
            activeRestockTarget = null;
            activeRestockPlacement = null;
            activeWork = null;

            if (outcome.Status == MoveState.Arrived)
            {
                badge = StaffMoveBadge.Arrived;
                if (finishedRest)
                {
                    isEmployeeResting = true;
                    activeWorkRole = StaffWorkRole.Idle;
                    currentAction = "REST";
                    badge = StaffMoveBadge.Idle;
                    Feedback(CommandFeedbackKind.Info, "휴식 위치에 도착해 쉬고 있습니다.");
                    UpdateHud();
                    return;
                }

                var integratedStore = GetComponent<IntegratedNpcSession>();
                bool canDamageRestock = finishedRestock && integratedStore != null &&
                    integratedStore.VisitReviewsEnabled && ui.CurrentMode == UiScreenMode.InGame;
                if (canDamageRestock &&
                    (finishedAction == EmployeeAction.ACCEPT_NORMAL || finishedAction == EmployeeAction.ACCEPT_COMPLAIN) &&
                    StoreVisitReviews.IsStockingMistake(personality.stress, personality.fatigue, random.NextDouble()))
                    finishedAction = EmployeeAction.MISTAKE;

                if (finishedRestock && (!canDamageRestock || finishedAction == EmployeeAction.MISTAKE) &&
                    TryHandleStockSlip(finishedAction, placement))
                    return;

                if (finishedRestock && finishedAction != EmployeeAction.MISTAKE)
                    employeeAnimation?.PlayStockOnce(placement);
                if (finishedWork != null)
                {
                    if (finishedAction == EmployeeAction.MISTAKE)
                    {
                        activeWorkRole = StaffWorkRole.Idle;
                        currentAction = "MISTAKE";
                        stressFloat = StressRules.ClampStat(stressFloat + 5f);
                        personality.stress = Mathf.Clamp(Mathf.RoundToInt(stressFloat), 0, 100);
                        string message = finishedWork + " 목적지에 도착했으나 업무 실수가 발생했습니다.";
                        if (canDamageRestock)
                            message = integratedStore.TryDamageRestock(finishedTarget, out string damaged)
                                ? finishedWork + " 실패: " + damaged + " 1개가 파손되어 재고에서 제외됐습니다."
                                : finishedWork + " 실패: 판매 가능한 재고가 없어 파손 없이 보충을 중단했습니다.";
                        Feedback(CommandFeedbackKind.SystemOrMoveError, message);
                        UpdateHud();
                        if (stressFloat >= StoreEndingRules.StressOverflowThreshold)
                        {
                            TriggerStressOverflowEnding();
                        }
                        return;
                    }

                    currentAction = finishedAction.ToString();
                    if (finishedDiningBin)
                    {
                        BeginDiningBinCleaning();
                    }
                    else if (activeWorkRole == StaffWorkRole.Checkout)
                    {
                        Feedback(CommandFeedbackKind.Accepted, "계산대에 도착했습니다. 손님이 오면 결제를 진행합니다.");
                    }
                    else if (finishedRestock && integratedStore != null && integratedStore.TryRestock(finishedTarget, out string item))
                    {
                        activeWorkRole = StaffWorkRole.Idle;
                        Feedback(CommandFeedbackKind.Accepted, finishedWork + " 완료: " + item + " 재고 3개 보충.");
                        if (ApplyTaskCompletionStressAndFatigue(StaffWorkRole.Restock)) return;
                    }
                    else if (finishedClean && integratedStore != null)
                    {
                        if (finishedCleanSpillId < 10000)
                        {
                            // 바닥 오염은 도착 후 2.6초 동안 빗자루 청소 모션·사운드·실시간 닦기를 진행한 뒤 완료한다.
                            cleanAnimationTotalDuration = EmployeeFloorCleanDurationSeconds;
                            cleanAnimationRemaining = EmployeeFloorCleanDurationSeconds;
                            pendingCleanFinishSpillId = finishedCleanSpillId;
                            activeWorkRole = StaffWorkRole.Other;
                            if (employeeAnimation != null && employeeAnimation.CanPlay(NpcAnimationState.Clean))
                            {
                                employeeAnimation.Play(NpcAnimationState.Clean);
                            }
                            bool started = integratedStore.UpdateEmployeeSpillCleaning(
                                pendingCleanFinishSpillId,
                                employee.transform.position,
                                0.02f,
                                isCleaning: true);
                            if (!started)
                            {
                                StopEmployeeCleaningPhase();
                                activeWorkRole = StaffWorkRole.Idle;
                                Feedback(CommandFeedbackKind.Info, "해당 오염은 이미 처리되었습니다.");
                                if (autoContinueCleaning && TryDispatchNextCleanTarget(integratedStore, finishedCleanSpillId))
                                {
                                    return;
                                }
                                autoContinueCleaning = false;
                            }
                            else
                            {
                                Feedback(CommandFeedbackKind.Accepted, "바닥 오염을 닦고 있습니다...");
                            }
                        }
                        else
                        {
                            PlayEmployeeEventActionMotion(finishedCleanSpillId, integratedStore);
                            bool cleaned = integratedStore.TryCompleteClean(finishedCleanSpillId, employee.transform.position, out _);
                            activeWorkRole = StaffWorkRole.Idle;
                            if (!cleaned)
                            {
                                StopEmployeeCleaningPhase();
                                employeeAnimation?.ClearEvent();
                                Feedback(CommandFeedbackKind.Info, $"{finishedWork} 이벤트가 이미 종료되었습니다.");
                            }
                            if (cleaned && ApplyTaskCompletionStressAndFatigue(StaffWorkRole.Other))
                            {
                                ResetContinuousCleaningState();
                                return;
                            }

                            if (autoContinueCleaning && finishedCleanSpillId < 30000)
                            {
                                if (cleaned && employeeAnimation != null && employeeAnimation.IsPlayingEvent)
                                {
                                    pendingContinueCleanAfterEvent = true;
                                    lastCompletedCleanSpillId = finishedCleanSpillId;
                                }
                                else if (TryDispatchNextCleanTarget(integratedStore, finishedCleanSpillId))
                                {
                                    return;
                                }
                                else
                                {
                                    autoContinueCleaning = false;
                                }
                            }
                            else
                            {
                                ResetContinuousCleaningState();
                            }
                        }
                    }
                    else
                    {
                        StaffWorkRole completedRole = activeWorkRole != StaffWorkRole.Idle
                            ? activeWorkRole
                            : (finishedRestock ? StaffWorkRole.Restock : StaffWorkRole.Other);
                        activeWorkRole = StaffWorkRole.Idle;
                        Feedback(CommandFeedbackKind.Accepted, finishedWork + " 업무를 완료했습니다.");
                        if (ApplyTaskCompletionStressAndFatigue(completedRole)) return;
                    }
                }
                else
                {
                    activeWorkRole = StaffWorkRole.Idle;
                    currentAction = "IDLE";
                    Feedback(CommandFeedbackKind.Info, "지정한 위치에 도착했습니다.");
                }
            }
            else if (outcome.Status == MoveState.Cancelled)
            {
                ResetContinuousCleaningState();
                activeWorkRole = StaffWorkRole.Idle;
                currentAction = "IDLE";
                badge = StaffMoveBadge.Cancelled;
                Feedback(CommandFeedbackKind.Info, "직원 이동이 취소되었습니다.");
            }
            else
            {
                ResetContinuousCleaningState();
                activeWorkRole = StaffWorkRole.Idle;
                currentAction = "IDLE";
                badge = StaffMoveBadge.Failed;
                Feedback(CommandFeedbackKind.SystemOrMoveError, "이동 실패: " + outcome.Failure);
            }

            UpdateHud();
        }

        private void OnRestWorkRequested()
        {
            CancelWork();
            StartMovingToRestPosition(emitFeedback: true);
        }

        private Vector3 ResolveRestPosition()
        {
            if (restDestination != null)
            {
                return restDestination.position;
            }

            Transform targetRest = GameObject.Find("Target_Rest")?.transform;
            if (targetRest != null)
            {
                return targetRest.position;
            }

            if (hasEmployeeHomeRestPosition)
            {
                return employeeHomeRestPosition;
            }

            return employee != null ? employee.transform.position : Vector3.zero;
        }

        private void StartMovingToRestPosition(bool emitFeedback)
        {
            if (employee == null || movement == null)
            {
                isEmployeeResting = true;
                currentAction = "REST";
                UpdateHud();
                return;
            }

            Vector3 desired = ResolveRestPosition();
            if (NavMesh.SamplePosition(desired, out NavMeshHit hit, 2.0f, NavMesh.AllAreas))
            {
                desired = hit.position;
            }

            Vector3 diff = desired - employee.transform.position;
            diff.y = 0f;
            if (diff.sqrMagnitude <= 0.42f)
            {
                activeMoveIsRest = false;
                isEmployeeResting = true;
                activeWorkRole = StaffWorkRole.Idle;
                currentAction = "REST";
                badge = StaffMoveBadge.Idle;
                UpdateHud();
                if (emitFeedback)
                {
                    Feedback(CommandFeedbackKind.Info, "직원이 자기 자리에서 휴식합니다.");
                }
                return;
            }

            MoveReceipt receipt = movement.RequestMove(new WorldPoint(desired.x, desired.y, desired.z));
            if (receipt.Accepted)
            {
                activeMove = receipt.RequestId;
                lastArrivedMove = 0;
                activeMoveIsRest = true;
                activeMoveIsRestock = false;
                activeMoveIsClean = false;
                activeCleanSpillId = -1;
                ResetContinuousCleaningState();
                activeRestockTarget = null;
                activeWork = null;
                isEmployeeResting = false;
                activeWorkRole = StaffWorkRole.Idle;
                currentAction = "REST";
                badge = StaffMoveBadge.Moving;
                UpdateHud();
                if (emitFeedback)
                {
                    Feedback(CommandFeedbackKind.Info, "직원이 자기 자리(휴식 위치)로 이동합니다.");
                }
            }
            else
            {
                activeMoveIsRest = false;
                isEmployeeResting = true;
                currentAction = "REST";
                UpdateHud();
                if (emitFeedback)
                {
                    Feedback(CommandFeedbackKind.Info, "직원이 현재 위치에서 휴식합니다.");
                }
            }
        }

        private void CancelActiveRestMoveIfNeeded()
        {
            if (!activeMoveIsRest) return;
            activeMoveIsRest = false;
            isEmployeeResting = false;
            if (activeMove != 0 && movement != null)
            {
                movement.Cancel(activeMove);
                activeMove = 0;
            }
        }

        private void PlayEmployeeEventActionMotion(int encodedEventId, IntegratedNpcSession integratedStore)
        {
            if (employeeAnimation == null || !employeeAnimation.isActiveAndEnabled || employee == null)
            {
                return;
            }

            Vector3 empPos = employee.transform.position;
            Vector3 empForward = employee.transform.forward;
            if (encodedEventId >= 70000)
            {
                // 질문 손님 매대 안내는 도착 직후 TryCompleteQuestionByEmployee에서 실제 매대 방향 Point 모션을 재생한다.
                return;
            }
            if (encodedEventId >= 60000)
            {
                // 6일차 방화범 휴대폰 112 전화 신고 (스마트폰 소품 + PhoneCall 모션)
                const float phoneCallDuration = 2.6f;
                AttachEmployeePhoneProp(phoneCallDuration);
                if (!employeeAnimation.PlayEvent(NpcAnimationState.PhoneCall, duration: phoneCallDuration))
                {
                    employeeAnimation.PlayEvent(NpcAnimationState.IdleTexting, duration: phoneCallDuration);
                }
            }
            else if (encodedEventId >= 50000)
            {
                // 3일차 담배 전달
                Vector3 handoffTarget = empPos + empForward * 0.65f + Vector3.up * 1.15f;
                employeeAnimation.PlayEvent(NpcAnimationState.Handoff, handoffTarget, duration: 1.6f);
            }
            else if (encodedEventId >= 40000)
            {
                // 6일차 도둑 검거 제지 제스처
                employeeAnimation.PlayEvent(NpcAnimationState.StopGesture, duration: 1.8f);
            }
            else if (encodedEventId >= 30000)
            {
                // 5일차 배수구 쪼그려 조작
                Vector3 drainTarget = empPos + empForward * 0.45f + Vector3.up * 0.12f;
                employeeAnimation.PlayEvent(NpcAnimationState.CrouchInteract, drainTarget, duration: 2.0f);
            }
            else if (encodedEventId >= 20000)
            {
                // 4일차 진상 매대 바닥 상품 줍기
                Vector3 pickupTarget = empPos + empForward * 0.50f + Vector3.up * 0.18f;
                if (!employeeAnimation.PlayEvent(NpcAnimationState.GroundPickup, pickupTarget, duration: 2.0f))
                {
                    StartFallbackEmployeeCleanMotion(integratedStore);
                }
            }
            else if (encodedEventId >= 10000)
            {
                // 4일차 취식 테이블 쓰레기 닦기
                if (!employeeAnimation.PlayEvent(NpcAnimationState.CleanTable, duration: 2.2f))
                {
                    StartFallbackEmployeeCleanMotion(integratedStore);
                }
            }
        }

        private void AttachEmployeePhoneProp(float durationSeconds)
        {
            ClearEmployeePhoneProp();
            if (employee == null) return;

            Animator empAnimator = employee.GetComponentInChildren<Animator>(true);
            Transform rightHand = empAnimator != null && empAnimator.isHuman
                ? empAnimator.GetBoneTransform(HumanBodyBones.RightHand)
                : null;

            GameObject root = new GameObject("Employee_CallSmartphoneProp");
            if (rightHand != null)
            {
                root.transform.SetParent(rightHand, false);
                root.transform.localPosition = new Vector3(0.015f, 0.045f, 0.030f);
                root.transform.localRotation = Quaternion.Euler(14f, 12f, -12f);
            }
            else
            {
                root.transform.SetParent(employee.transform, false);
                root.transform.localPosition = new Vector3(0.18f, 1.48f, 0.14f);
                root.transform.localRotation = Quaternion.Euler(12f, -20f, 18f);
            }

            GameObject phonePrefab = Resources.Load<GameObject>("Tools/Phone/EmployeePhone");
            if (phonePrefab != null)
            {
                GameObject model = Instantiate(phonePrefab, root.transform, false);
                model.name = "EmployeePhoneAsset";
                model.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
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

                MeshFilter mf = model.GetComponentInChildren<MeshFilter>(true);
                if (mf != null && mf.sharedMesh != null)
                {
                    Bounds meshBounds = mf.sharedMesh.bounds;
                    if (meshBounds.size.z > meshBounds.size.y)
                    {
                        model.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                    }

                    float maxExtent = Mathf.Max(meshBounds.size.x, Mathf.Max(meshBounds.size.y, meshBounds.size.z));
                    float uniformScale = maxExtent > 0.0001f ? (0.142f / maxExtent) : 1f;
                    model.transform.localScale = Vector3.one * uniformScale;
                    model.transform.localPosition = -(model.transform.localRotation * (meshBounds.center * uniformScale));
                }
            }
            else
            {
                if (employeePhoneBodyMat == null)
                {
                    Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                    employeePhoneBodyMat = new Material(shader) { color = new Color(0.10f, 0.12f, 0.16f, 1f) };
                    if (employeePhoneBodyMat.HasProperty("_BaseColor"))
                    {
                        employeePhoneBodyMat.SetColor("_BaseColor", new Color(0.10f, 0.12f, 0.16f, 1f));
                    }
                }
                if (employeePhoneScreenMat == null)
                {
                    Shader unlit = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color") ?? Shader.Find("Standard");
                    employeePhoneScreenMat = new Material(unlit) { color = new Color(0.24f, 0.76f, 1.00f, 1f) };
                    if (employeePhoneScreenMat.HasProperty("_BaseColor"))
                    {
                        employeePhoneScreenMat.SetColor("_BaseColor", new Color(0.24f, 0.76f, 1.00f, 1f));
                    }
                }

                GameObject body = GameObject.CreatePrimitive(PrimitiveType.Cube);
                body.name = "PhoneBody";
                body.transform.SetParent(root.transform, false);
                body.transform.localPosition = Vector3.zero;
                body.transform.localScale = new Vector3(0.068f, 0.132f, 0.012f);
                Collider bodyCol = body.GetComponent<Collider>();
                if (bodyCol != null) Destroy(bodyCol);
                Renderer bodyRend = body.GetComponent<Renderer>();
                if (bodyRend != null) bodyRend.sharedMaterial = employeePhoneBodyMat;

                GameObject screen = GameObject.CreatePrimitive(PrimitiveType.Cube);
                screen.name = "PhoneScreen";
                screen.transform.SetParent(root.transform, false);
                screen.transform.localPosition = new Vector3(0f, 0.002f, 0.005f);
                screen.transform.localScale = new Vector3(0.056f, 0.112f, 0.004f);
                Collider screenCol = screen.GetComponent<Collider>();
                if (screenCol != null) Destroy(screenCol);
                Renderer screenRend = screen.GetComponent<Renderer>();
                if (screenRend != null) screenRend.sharedMaterial = employeePhoneScreenMat;
            }

            employeePhoneProp = root;
            employeePhonePropRemaining = Mathf.Max(0.6f, durationSeconds);
        }

        private void TickEmployeePhoneProp(float dt)
        {
            if (employeePhoneProp == null) return;
            if (ui != null && (ui.IsPauseMenuOpen || ui.IsSettingsOpen || ui.IsTransitionFading)) return;

            employeePhonePropRemaining -= dt;
            if (employeePhonePropRemaining <= 0f || (employeeAnimation != null && !employeeAnimation.IsPlayingEvent))
            {
                ClearEmployeePhoneProp();
            }
        }

        private void ClearEmployeePhoneProp(bool destroyMaterials = false)
        {
            employeePhonePropRemaining = 0f;
            if (employeePhoneProp != null)
            {
                Destroy(employeePhoneProp);
                employeePhoneProp = null;
            }
            if (destroyMaterials)
            {
                if (employeePhoneBodyMat != null)
                {
                    Destroy(employeePhoneBodyMat);
                    employeePhoneBodyMat = null;
                }
                if (employeePhoneScreenMat != null)
                {
                    Destroy(employeePhoneScreenMat);
                    employeePhoneScreenMat = null;
                }
            }
        }

        private void StartFallbackEmployeeCleanMotion(IntegratedNpcSession integratedStore)
        {
            cleanAnimationTotalDuration = 2.4f;
            cleanAnimationRemaining = 2.4f;
            pendingCleanFinishSpillId = -1;
            if (employeeAnimation != null && employeeAnimation.CanPlay(NpcAnimationState.Clean))
            {
                employeeAnimation.Play(NpcAnimationState.Clean);
            }
            integratedStore?.SetEmployeeSweepAudioActive(true);
        }

        private void ResetContinuousCleaningState()
        {
            autoContinueCleaning = false;
            pendingContinueCleanAfterEvent = false;
            lastCompletedCleanSpillId = -1;
            consecutiveCleanSpotsDone = 0;
        }

        private bool TryDispatchNextCleanTarget(IntegratedNpcSession integratedStore, int previousSpillId)
        {
            if (!autoContinueCleaning ||
                integratedStore == null ||
                employee == null ||
                movement == null ||
                ui == null ||
                ui.CurrentMode != UiScreenMode.InGame)
            {
                ResetContinuousCleaningState();
                return false;
            }

            if (activeMove != 0 ||
                angerTimeRemaining > 0f ||
                walkingFallSuspended ||
                stressFloat >= StoreEndingRules.StressOverflowThreshold ||
                consecutiveCleanSpotsDone >= MaxConsecutiveCleanSpotsPerCommand)
            {
                ResetContinuousCleaningState();
                return false;
            }

            if (!integratedStore.TryGetNearestCleanTarget(employee.transform.position, out Vector3 nextPos, out int nextSpillId) ||
                nextSpillId < 0 ||
                nextSpillId == previousSpillId)
            {
                ResetContinuousCleaningState();
                return false;
            }

            MoveReceipt nextMove = movement.RequestMove(new WorldPoint(nextPos.x, nextPos.y, nextPos.z));
            if (!nextMove.Accepted)
            {
                ResetContinuousCleaningState();
                return false;
            }

            isEmployeeResting = false;
            activeMoveIsRest = false;
            activeMoveIsClean = true;
            activeCleanSpillId = nextSpillId;
            activeMove = nextMove.RequestId;
            lastArrivedMove = 0;
            activeMoveIsRestock = false;
            diningBinWork = DiningBinWork.None;
            activeRestockTarget = null;
            activeRestockPlacement = null;
            activeWorkRole = StaffWorkRole.Other;
            activeMoveAction = EmployeeAction.ACCEPT_NORMAL;
            activeWork = WorkDescription(EmployeeAction.CLEAN, "DEFAULT");
            badge = StaffMoveBadge.Moving;
            consecutiveCleanSpotsDone++;
            UpdateHud();
            Feedback(CommandFeedbackKind.Accepted, "남은 오염 구역이 있어 다음 청소 위치로 이동합니다.");
            return true;
        }

        private void StopEmployeeCleaningPhase()
        {
            cleanAnimationRemaining = 0f;
            pendingCleanFinishSpillId = -1;
            var integratedClean = GetComponent<IntegratedNpcSession>();
            integratedClean?.SetEmployeeSweepAudioActive(false);
        }

        private void BeginDiningBinCleaning()
        {
            if (diningWasteBin == null || employeeAnimation == null)
            {
                activeWorkRole = StaffWorkRole.Idle;
                return;
            }

            Transform employeeTransform = employee.transform;
            Vector3 direction = Vector3.ProjectOnPlane(diningWasteBin.transform.position - employeeTransform.position, Vector3.up);
            if (direction.sqrMagnitude > 0.01f) employeeTransform.rotation = Quaternion.LookRotation(direction);
            if (employeeAnimation.PlayEvent(NpcAnimationState.Clean, duration: 2.4f))
            {
                diningBinWork = DiningBinWork.Cleaning;
                Feedback(CommandFeedbackKind.Accepted, "쓰레기통에 도착해 비우는 중입니다.");
                return;
            }

            activeWorkRole = StaffWorkRole.Idle;
            Feedback(CommandFeedbackKind.SystemOrMoveError, "쓰레기통 비우기를 시작하지 못했습니다.");
        }

        private void OnDiningBinCleaningFinished()
        {
            if (diningBinWork != DiningBinWork.Cleaning) return;

            diningBinWork = DiningBinWork.None;
            activeWorkRole = StaffWorkRole.Idle;
            currentAction = "IDLE";
            if (diningWasteBin != null) diningWasteBin.Empty();
            Feedback(CommandFeedbackKind.Accepted, "쓰레기통을 비우고 주변을 청소했습니다.");
            if (!ApplyTaskCompletionStressAndFatigue(StaffWorkRole.Other)) UpdateHud();
        }

        private void CancelDiningBinWork()
        {
            diningBinWork = DiningBinWork.None;
            if (employeeAnimation != null && employeeAnimation.IsCleaningDiningBin) employeeAnimation.ClearEvent();
        }

        private void CancelWork()
        {
            isEmployeeResting = false;
            activeMoveIsRest = false;
            activeMoveIsClean = false;
            activeCleanSpillId = -1;
            ResetContinuousCleaningState();
            StopEmployeeCleaningPhase();
            generation++;
            CancelEmployeeMistakes();
            CancelDiningBinWork();
            if (employeeAnimation != null && employeeAnimation.IsPlayingEvent)
                employeeAnimation.ClearEvent();
            lastArrivedMove = 0;
            processing = false;
            if (recording && microphone != null) { recording = false; microphone.StopRecord(); }
            var previousDecision = decisionCancellation;
            decisionCancellation = null;
            inferenceInFlight = false;
            previousDecision?.Cancel();
            CancelDialogue();
            if (activeMove != 0 && !movement.Cancel(activeMove)) activeMove = 0;
            // Cancel may deliver its completion on a later frame. Stop exposing
            // Checkout/Arrived immediately while keeping the id for that callback.
            activeWork = null;
            activeMoveIsRestock = false;
            activeRestockTarget = null;
            activeRestockPlacement = null;
            activeWorkRole = StaffWorkRole.Idle;
            currentAction = "IDLE";
            badge = activeMove == 0 ? StaffMoveBadge.Idle : StaffMoveBadge.Cancelled;
            ui.PushVoiceStage(VoiceProcessStage.Idle, "");
            UpdateHud();
        }

        private void SupersedePendingDecision()
        {
            if (!inferenceInFlight) return;
            generation++;
            var previous = decisionCancellation;
            decisionCancellation = null;
            inferenceInFlight = false;
            processing = false;
            previous?.Cancel();
        }

        private void UpdateHud()
        {
            if (ui == null) return;
            StaffWorkRole displayedRole = activeWorkRole != StaffWorkRole.Idle
                ? activeWorkRole
                : (activeMove == 0 || activeMoveIsRest || badge == StaffMoveBadge.Cancelled ? StaffWorkRole.Idle : (activeMoveIsRestock ? StaffWorkRole.Restock : StaffWorkRole.Other));
            ui.UpdateEmployeeHud(new EmployeeHudSnapshot(personality.employeeName, personality.traits,
                displayedRole, currentAction, badge,
                personality.stress, personality.fatigue, personality.loyalty));
        }

        private void Fail(CommandFeedbackKind kind, string message)
        {
            processing = false;
            ui.PushVoiceStage(VoiceProcessStage.Idle, transcript);
            Feedback(kind, message);
        }

        private void Feedback(CommandFeedbackKind kind, string message)
        {
            Debug.Log("[VoiceIntegration] " + message);
            if (ui != null) ui.PushCommandFeedback(new VoiceCommandFeedback(kind, transcript, currentAction, message));
        }

        private bool IsCurrent(int request) => this != null && isActiveAndEnabled && request == generation && ui != null && ui.CurrentMode == UiScreenMode.InGame;

        private void OnApplicationQuit() => isQuitting = true;

        private void OnDisable()
        {
            CancelEmployeeMistakes();
            CancelDiningBinWork();
            if (employeeAnimation != null && employeeAnimation.IsPlayingEvent)
                employeeAnimation.ClearEvent();
            if (employeeAnimation != null)
            {
                employeeAnimation.WalkingFallImpacted -= OnWalkingFallImpacted;
                employeeAnimation.DiningBinCleaningFinished -= OnDiningBinCleaningFinished;
            }
            if (angerTimeRemaining > 0f) EndAngerReaction();
            isEmployeeResting = false;
            activeMoveIsRest = false;
            activeMoveIsClean = false;
            activeCleanSpillId = -1;
            ResetContinuousCleaningState();
            StopEmployeeCleaningPhase();
            ClearEmployeePhoneProp(destroyMaterials: true);
            if (!isQuitting && employeeAnimation != null && employeeAnimation.isActiveAndEnabled)
                employeeAnimation.SetPaused(false);
            generation++;
            personaEvaluationClient?.Dispose();
            personaEvaluationClient = null;
            stagedPersonaEvaluation = null;
            diagnosticAudio = null;
            selectedDestination = null;
            recordedDestination = null;
            cursorWasLocked = false;
            if (microphone != null)
            {
                microphone.OnRecordStop -= OnRecordingStopped;
                if (recording && microphone.IsRecording) microphone.StopRecord();
            }
            recording = processing = false;
            decisionCancellation?.Cancel();
            CancelDialogue();
            if (movement != null)
            {
                movement.Finished -= OnMovementFinished;
                if (activeMove != 0) movement.Cancel(activeMove);
            }
            activeMove = 0;
            activeRestockTarget = null;
            activeWorkRole = StaffWorkRole.Idle;
            if (ui != null)
            {
                ui.PersonaConfirmed -= OnPersonaConfirmed;
                ui.TextCommandSubmitted -= SubmitText;
                ui.CancelWorkRequested -= OnRestWorkRequested;
                ui.VoiceRecordToggleRequested -= OnVoiceRecordToggleRequested;
                ui.DayStarted -= OnDayStarted;
                ui.EmployeeTaskCompleted -= OnEmployeeTaskCompleted;
            }
            subscribed = false;
        }
    }

    public sealed class VoiceCursorGate : MonoBehaviour, ICursorLockGate
    {
        private IPlayerInputGate gate;
        public void Initialize(IPlayerInputGate inputGate) { gate = inputGate; }
        public IDisposable AcquireLock(string reason) => gate.AcquireLock(reason);
        public bool IsLocked => gate != null && gate.IsLocked;
    }
}
