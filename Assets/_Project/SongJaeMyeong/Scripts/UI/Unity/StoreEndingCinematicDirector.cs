using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using OpenSourceTeam6.Customers.Unity;
using OpenSourceTeam6.Time.Unity;
using OpenSourceTeam6.UI.Core;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace OpenSourceTeam6.UI.Unity
{
    using Camera = UnityEngine.Camera;
    using Object = UnityEngine.Object;
    using Random = UnityEngine.Random;
    using Time = UnityEngine.Time;

    /// <summary>
    /// 3대 시네마틱 3D 엔딩 런타임 연출 디렉터.
    /// - 진엔딩 (NormalEnding1_SuccessLowStress): 7일차 완수 + 스트레스 60 미만 → 밝은 대리석·금괴·초록 지폐 타워 억만장자 펜트하우스
    /// - 알바 폭주 엔딩 (BadEnding2_StressOverflow): 스트레스 100 도달/초과 → 실제 편의점 앞 시한폭탄 카운트다운·연쇄 대폭발·알바생 퇴장
    /// - 방화범 엔딩 (BadEnding3_Arsonist): 6일차 방화범 신고 실패 → 실제 편의점 야간 전소 화재·방화범·휘발유통 시네마틱
    /// 씬 파일 수정 없이 런타임에 동적 스테이지/카메라/조명을 구성하고, 종료 시 모든 조명·안개·오브젝트를 원복한다.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class StoreEndingCinematicDirector : MonoBehaviour
    {
        private const string GoldIgnotsResourcePath = "Endings/Gold/Gold_Ignots";
        private const string SingleIngotResourcePath = "Endings/Gold/1_ignot";
        private const string MedievalCoinsResourcePath = "Endings/Gold/Coins";
        private const string DevtoidCoinsResourcePath = "Endings/Gold/GoldCoins";
        private const string GoldCoinsMatResourcePath = "Endings/Gold/Materials/Gold Coins Mat";

        private const string WallOfFireResourcePath = "Endings/PyroParticles/WallOfFire";
        private const string SmallFiresResourcePath = "Endings/PyroParticles/SmallFires";
        private const string CampFireResourcePath = "Endings/PyroParticles/CampFire";
        private const string FireExplosionResourcePath = "Endings/PyroParticles/FireExplosion";
        private const string FlamestrikeResourcePath = "Endings/PyroParticles/Flamestrike";

        private const string PistolShotAudioResourcePath = "Audio/SFX_PistolShot";
        private const string TimeBombBeepAudioResourcePath = "Audio/SFX_TimeBombBeep";
        private const string Normal1BillionaireBgmResourcePath = "Audio/BGM_Ending_Normal1_Billionaire";
        private const string Normal2LonelyBgmResourcePath = "Audio/BGM_Ending_Normal2_Lonely";
        private const string Bad1ShortfallBgmResourcePath = "Audio/BGM_Ending_Bad1_Shortfall";
        private const string Bad2BombBgmResourcePath = "Audio/BGM_Ending_Bad2_Bomb";

        private static readonly Vector3 BillionaireRoomOrigin = new Vector3(0f, 80f, 0f);

        private static readonly FieldInfo RosterPrefabsField =
            typeof(NpcCharacterRoster).GetField("characterPrefabs", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo RosterAnimatorField =
            typeof(NpcCharacterRoster).GetField("animatorController", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo PopRosterField =
            typeof(NpcPopulationController).GetField("characterRoster", BindingFlags.Instance | BindingFlags.NonPublic);

        private struct SavedLightState
        {
            public Light Light;
            public Quaternion Rotation;
            public Color Color;
            public float Intensity;
            public LightShadows Shadows;
        }

        private struct SavedRendererMaterials
        {
            public Renderer Renderer;
            public Material[] SharedMaterials;
        }

        private struct CharredMaterialEntry
        {
            public Material Material;
            public Color OriginalColor;
            public bool UsesBaseColor;
            public Color OriginalEmissionColor;
            public bool HasEmissionColor;
            public float OriginalSmoothness;
            public bool HasSmoothness;
            public float CharSpeedScale;
        }

        private struct SavedEnvironmentState
        {
            public bool Valid;
            public AmbientMode AmbientMode;
            public Color AmbientLight;
            public Color AmbientSkyColor;
            public Color AmbientEquatorColor;
            public Color AmbientGroundColor;
            public float AmbientIntensity;
            public float ReflectionIntensity;
            public bool Fog;
            public FogMode FogMode;
            public Color FogColor;
            public float FogDensity;
            public TimeEnvironmentController TimeEnv;
            public bool TimeEnvWasEnabled;
            public bool RainWasEnabled;
            public NpcPopulationController PopController;
            public bool PopControllerWasEnabled;
            public List<SavedLightState> DirectionalLights;
            public List<SavedLightState> IndoorLights;
            public List<GameObject> HiddenSceneObjects;
            public List<Renderer> HiddenRenderers;
            public List<SavedRendererMaterials> ModifiedRendererMaterials;
            public bool LobbyExteriorWasInactive;
            public GameObject LobbyExteriorObj;
            public bool RoofSignWasInactive;
            public GameObject RoofSignObj;
        }

        private struct ShortfallEnforcerActor
        {
            public Transform Root;
            public NpcCharacterAnimation Anim;
            public Animator Animator;
            public Animator GunAnimator;
            public Vector3[] EnterWaypoints;
            public Vector3[] ExitWaypoints;
            public float EnterDelay;
            public float ExitDelay;
            public GameObject MuzzleFlashObj;
            public Light MuzzleFlashLight;
        }

        private struct StoreLayoutInfo
        {
            public Bounds FloorBounds;
            public float StoreCenterX;
            public float StoreWidth;
            public float FrontZ;
            public float DoorX;
            public float SidewalkTopY;
        }

        private readonly List<Object> createdRuntimeAssets = new List<Object>();
        private readonly List<GameObject> spawnedTransientEffects = new List<GameObject>();
        private readonly List<GameObject> bombCollapsedSceneObjects = new List<GameObject>();
        private readonly List<CharredMaterialEntry> arsonCharMaterials = new List<CharredMaterialEntry>();

        private GameObject stageRoot;
        private Camera endingCamera;
        private GameObject hudCanvasObj;
        private Text hudTitleText;
        private Text hudNameText;
        private Text hudTraitsText;
        private Text hudAiQuoteText;
        private Text hudHintText;
        private Text hudToggleReportBtnLabel;
        private CancellationTokenSource aiEndingDialogueCts;

        private SavedEnvironmentState savedEnv;
        private Action onToggleReportCallback;
        private Action onReturnLobbyCallback;
        private Func<bool> isReportVisibleProvider;

        private StoreEndingType activeEndingType;
        private bool isPlaying;
        private bool autoPlayCinematic = true;
        private int manualShotIndex;
        private float cinematicElapsed;
        private float cinematicRevealLeadRemaining;
        private AudioSource endingBgmAudioSource;
        private AudioClip endingBgmClip;
        private float endingBgmTargetGain;
        private float endingBgmCurrentGain;
        private float endingBgmFadeSeconds = 0.8f;
        private bool endingBgmStarted;
        private bool endingBgmDeferredUntilBombDetonation;

        private sealed class BillionairePerformer
        {
            public Transform Root;
            public Vector3 BaseWorldPos;
            public Quaternion BaseWorldRot;
            public NpcCharacterAnimation Anim;
            public Animator Animator;
            public GameObject MoneyGunObj;
            public Transform MoneyGunMuzzle;
            public float NextBillEmitTime;
            public float GrooveOffset;
        }

        private sealed class FlyingMoneyBill
        {
            public Transform Transform;
            public Vector3 Velocity;
            public Vector3 SpinEuler;
            public float Age;
            public float Lifetime;
            public float FlutterSeed;
            public bool Active;
        }

        // Billionaire shot presets (relative to BillionaireRoomOrigin)
        private Vector3 bWideStart;
        private Vector3 bWideEnd;
        private Vector3 bLookTarget;
        private Vector3 bLowAnglePos;
        private Vector3 bCloseUpPos;
        private readonly List<BillionairePerformer> billionairePerformers = new List<BillionairePerformer>(2);
        private readonly List<FlyingMoneyBill> billionaireMoneyBills = new List<FlyingMoneyBill>(72);
        private int billionaireNextBillPoolIdx;
        private float billionaireAnimElapsed;
        private int billionaireActivePerformanceMode; // 0=MoneyGun, 1=Dance1(Standing_Dancing), 2=Dance2(PartyHandsUp)

        private NpcCharacterAnimation lonelyPlayerAnim;
        private Animator lonelyPlayerAnimator;
        private float lonelyPoseElapsed;
        private Vector3 lWideStart;
        private Vector3 lWideEnd;
        private Vector3 lWideLook;
        private Vector3 lPlayerClosePos;
        private Vector3 lPlayerCloseLook;
        private Vector3 lMessageClosePos;
        private Vector3 lMessageCloseLook;

        // Arson shot presets & dynamic state (world space aligned to real store)
        private Vector3 aWideStart;
        private Vector3 aWideEnd;
        private Vector3 aWideLook;
        private Vector3 aPlayerCryingShotPos;
        private Vector3 aPlayerCryingLook;
        private Vector3 aInteriorFirePos;
        private Vector3 aInteriorLook;
        private Light[] arsonFlickerLights = Array.Empty<Light>();
        private Transform arsonistRoot;
        private NpcCharacterAnimation arsonistAnim;
        private Vector3 arsonistStartPos;
        private Vector3 arsonistEscapeDir;
        private float arsonSceneElapsed;

        // Bomb Terror state & shots
        private Vector3 tHeroStartPos;
        private Vector3 tHeroMidPos;
        private Vector3 tHeroLonelyEndPos;
        private Vector3 tHeroLookTarget;
        private Vector3 tLonelyRuinsLookTarget;
        private Vector3 tWideShotPos;
        private Vector3 tWideLookTarget;
        private Vector3 tBombShotPos;
        private Vector3 tBombLookTarget;
        private StoreLayoutInfo bombStoreLayout;

        private Transform bombPartTimerRoot;
        private NpcCharacterAnimation bombPartTimerAnim;
        private Transform bombDetonatorArm;
        private Quaternion bombDetonatorInitialRot = Quaternion.identity;
        private Quaternion bombPartTimerInitialRot = Quaternion.identity;
        private Vector3 bombPartTimerInitialPos;
        private Vector3 bombWalkExitDir;
        private Vector3 bombBlastLookTarget;
        private const float BombFireRecoilDuration = 1.45f;
        private GameObject bombPropObj;
        private GameObject bombRuinsRoot;
        private Light bombBlinkLight;
        private Light bombFlashLight;
        private Light bombRuinsSparkLight;
        private Rigidbody[] bombDebrisBodies = Array.Empty<Rigidbody>();
        private Vector3[] bombDebrisInitPos = Array.Empty<Vector3>();
        private Quaternion[] bombDebrisInitRot = Array.Empty<Quaternion>();
        private bool bombDetonated;
        private bool bombWalkingAway;
        private bool bombPartTimerExited;
        private float bombPostBlastElapsed;
        private float bombShakeTime;
        private float bombShakeMagnitude;
        private AudioSource bombBeepAudioSource;
        private AudioClip bombBeepClip;
        private Coroutine bombSequenceCoroutine;

        // Target Shortfall (매장 내부 양복 조직원 처형 엔딩) state & shots
        [SerializeField] private GameObject customEnforcerHandgunPrefab;
        private Vector3 sMainStaticCamPos;
        private Vector3 sMainStaticLook;
        private Vector3 sCloseStandoffCamPos;
        private Vector3 sCloseStandoffLook;
        private Vector3 sOverheadCamPos;
        private Vector3 sOverheadLook;
        private Transform shortfallBossRoot;
        private Transform shortfallBossVisualRoot;
        private float shortfallBossStandingVisualY;
        private NpcCharacterAnimation shortfallBossAnim;
        private Animator shortfallBossAnimator;
        private Vector3 shortfallBossWorkPos;
        private Quaternion shortfallBossWorkRot = Quaternion.identity;
        private Vector3 shortfallBossWorkLookPos;
        private Quaternion shortfallBossFaceEnforcersRot = Quaternion.identity;
        private Vector3 shortfallBossFallForwardDir = Vector3.right;
        private Vector3 shortfallFallenBodyCenter;
        private Vector3 shortfallFallenTorsoCenter;
        private float shortfallIndoorFloorY;
        private float shortfallCeilingY = 3.15f;
        private float shortfallOverheadHeight = 2.55f;
        private Transform shortfallBloodPrimaryTr;
        private Transform shortfallBloodSecondaryTr;
        private Material shortfallBloodPrimaryMat;
        private Material shortfallBloodSecondaryMat;
        private bool shortfallUsesSpillBloodShader;
        private Light shortfallOverheadBodyLight;
        private bool shortfallBloodSpreading;
        private float shortfallBloodElapsed;
        private bool shortfallDoorEnterChimePlayed;
        private bool shortfallDoorExitChimePlayed;
        private bool shortfallOverheadCutApplied;
        private float shortfallOverheadElapsed;
        private Vector3 shortfallDoorPos;
        private ShortfallEnforcerActor[] shortfallEnforcers = Array.Empty<ShortfallEnforcerActor>();
        private AudioSource shortfallAudioSource;
        private AudioClip shortfallGunshotClip;
        private Image shortfallImpactFlashImg;
        private float shortfallImpactFlashAlpha;
        private float shortfallMuzzleFlashRemaining;
        private float shortfallShakeTime;
        private float shortfallShakeMagnitude;
        private int shortfallPhase; // 0=lead, 1=walking in, 2=aiming, 3=shot&fallen, 4=enforcers exiting, 5=overhead body shot
        private float shortfallPhaseElapsed;
        private Coroutine shortfallSequenceCoroutine;

        // Cached Pyro prefabs
        private GameObject prefabWallOfFire;
        private GameObject prefabSmallFires;
        private GameObject prefabCampFire;
        private GameObject prefabFireExplosion;
        private GameObject prefabFlamestrike;

        public bool IsPlaying => isPlaying;
        public StoreEndingType ActiveEndingType => activeEndingType;

        public static bool SupportsCinematic(StoreEndingType endingType)
        {
            return endingType == StoreEndingType.NormalEnding1_SuccessLowStress ||
                   endingType == StoreEndingType.NormalEnding2_SuccessHighStress ||
                   endingType == StoreEndingType.BadEnding1_TargetShortfall ||
                   endingType == StoreEndingType.BadEnding2_StressOverflow ||
                   endingType == StoreEndingType.BadEnding3_Arsonist;
        }

        private void OnDisable()
        {
            StopAndRestore();
        }

        private void OnDestroy()
        {
            StopAndRestore();
        }

        public void PlayCinematic(
            StoreEndingReport report,
            EmployeePersonaSetupData persona,
            float endingStress,
            string lastInGameEmployeeDialogue,
            Action onToggleReport,
            Action onReturnLobby,
            Func<bool> reportVisibleProvider,
            float initialRevealDelaySeconds = 0f,
            int retryDayNumber = 0,
            bool canRetryCurrent = false,
            bool canRetryPrevious = false,
            Action<GameOverRetryChoice> onRetry = null)
        {
            if (!SupportsCinematic(report.EndingType))
            {
                StopAndRestore();
                return;
            }

            StopAndRestore();

            activeEndingType = report.EndingType;
            onToggleReportCallback = onToggleReport;
            onReturnLobbyCallback = onReturnLobby;
            isReportVisibleProvider = reportVisibleProvider;

            isPlaying = true;
            autoPlayCinematic = true;
            manualShotIndex = 0;
            cinematicElapsed = 0f;
            cinematicRevealLeadRemaining = Mathf.Max(0f, initialRevealDelaySeconds);

            // 진행 중이던 일차 이벤트(비·침수·오염·도둑·방화범 등) 정리
            StoreDailyEventsController dailyEvents = FindAnyObjectByType<StoreDailyEventsController>();
            dailyEvents?.ClearAllActiveEvents(restoreRainAndCustomers: false);
            FindAnyObjectByType<StoreAudioManager>()?.StopBgm();

            CaptureEnvironmentSnapshot();
            CachePyroPrefabs();

            stageRoot = new GameObject($"EndingCinematicStage_{activeEndingType}");
            CreateEndingCamera();
            PrepareEndingBgmForActiveEnding();

            switch (activeEndingType)
            {
                case StoreEndingType.NormalEnding1_SuccessLowStress:
                    BuildBillionairePenthouseStage();
                    break;

                case StoreEndingType.NormalEnding2_SuccessHighStress:
                    BuildLonelyHighStressPenthouseStage();
                    break;

                case StoreEndingType.BadEnding1_TargetShortfall:
                    BuildTargetShortfallStage();
                    break;

                case StoreEndingType.BadEnding2_StressOverflow:
                    BuildBombTerrorStage();
                    break;

                case StoreEndingType.BadEnding3_Arsonist:
                    BuildArsonFireStage();
                    break;
            }

            string initialQuote = BuildFallbackEndingReactionQuote(activeEndingType, persona, lastInGameEmployeeDialogue);
            bool showRetryOptions = retryDayNumber > 0 && EndingPanelPresenter.IsFailureEnding(activeEndingType);
            BuildCinematicLetterboxHud(
                persona,
                initialQuote,
                retryDayNumber,
                canRetryCurrent,
                retryDayNumber > 1 && canRetryPrevious,
                showRetryOptions ? onRetry : null);
            if (activeEndingType != StoreEndingType.NormalEnding2_SuccessHighStress)
            {
                RequestLiveAiEndingReaction(activeEndingType, persona, endingStress);
            }
        }

        public void StopAndRestore()
        {
            CancelLiveAiEndingDialogue();

            if (bombSequenceCoroutine != null)
            {
                StopCoroutine(bombSequenceCoroutine);
                bombSequenceCoroutine = null;
            }
            if (shortfallSequenceCoroutine != null)
            {
                StopCoroutine(shortfallSequenceCoroutine);
                shortfallSequenceCoroutine = null;
            }
            if (bombBeepAudioSource != null) bombBeepAudioSource.Stop();
            if (shortfallAudioSource != null) shortfallAudioSource.Stop();
            if (endingBgmAudioSource != null) endingBgmAudioSource.Stop();

            ClearSpawnedTransientEffects();
            RestoreCollapsedBombBuilding();
            arsonCharMaterials.Clear();
            lonelyPlayerAnim = null;
            lonelyPlayerAnimator = null;
            lonelyPoseElapsed = 0f;

            isPlaying = false;

            // 씬 환경/머티리얼/오브젝트를 먼저 복원하고, 엔딩 카메라를 파괴하기 전에
            // 로비/1인칭 카메라를 동기적으로 켜서 "Display 1 No cameras rendering" 깜빡임을 원천 차단한다.
            RestoreEnvironmentSnapshot();
            WorkSceneCameraAndSensitivityController camCtrl = FindAnyObjectByType<WorkSceneCameraAndSensitivityController>();
            if (camCtrl != null)
            {
                camCtrl.SyncCameraModeImmediate();
            }

            if (hudCanvasObj != null)
            {
                Destroy(hudCanvasObj);
                hudCanvasObj = null;
                hudTitleText = null;
                hudNameText = null;
                hudTraitsText = null;
                hudAiQuoteText = null;
                hudHintText = null;
                hudToggleReportBtnLabel = null;
            }

            if (stageRoot != null)
            {
                Destroy(stageRoot);
                stageRoot = null;
            }

            endingCamera = null;
            cinematicRevealLeadRemaining = 0f;
            endingBgmAudioSource = null;
            endingBgmClip = null;
            endingBgmTargetGain = 0f;
            endingBgmCurrentGain = 0f;
            endingBgmStarted = false;
            endingBgmDeferredUntilBombDetonation = false;
            billionairePerformers.Clear();
            billionaireMoneyBills.Clear();
            billionaireNextBillPoolIdx = 0;
            billionaireAnimElapsed = 0f;
            billionaireActivePerformanceMode = 0;
            arsonFlickerLights = Array.Empty<Light>();
            arsonistRoot = null;
            arsonistAnim = null;
            arsonSceneElapsed = 0f;

            bombPartTimerRoot = null;
            bombPartTimerAnim = null;
            bombDetonatorArm = null;
            bombPropObj = null;
            bombRuinsRoot = null;
            bombBlinkLight = null;
            bombFlashLight = null;
            bombRuinsSparkLight = null;
            bombDebrisBodies = Array.Empty<Rigidbody>();
            bombDebrisInitPos = Array.Empty<Vector3>();
            bombDebrisInitRot = Array.Empty<Quaternion>();
            bombDetonated = false;
            bombWalkingAway = false;
            bombPartTimerExited = false;
            bombPostBlastElapsed = 0f;
            bombShakeTime = 0f;
            bombBeepAudioSource = null;
            bombBeepClip = null;

            shortfallBossRoot = null;
            shortfallBossVisualRoot = null;
            shortfallBossStandingVisualY = 0f;
            shortfallBossAnim = null;
            shortfallBossAnimator = null;
            shortfallBloodPrimaryTr = null;
            shortfallBloodSecondaryTr = null;
            shortfallBloodPrimaryMat = null;
            shortfallBloodSecondaryMat = null;
            shortfallUsesSpillBloodShader = false;
            shortfallOverheadBodyLight = null;
            shortfallBloodSpreading = false;
            shortfallBloodElapsed = 0f;
            shortfallDoorEnterChimePlayed = false;
            shortfallDoorExitChimePlayed = false;
            shortfallOverheadCutApplied = false;
            shortfallOverheadElapsed = 0f;
            shortfallEnforcers = Array.Empty<ShortfallEnforcerActor>();
            shortfallAudioSource = null;
            shortfallGunshotClip = null;
            shortfallImpactFlashImg = null;
            shortfallImpactFlashAlpha = 0f;
            shortfallMuzzleFlashRemaining = 0f;
            shortfallShakeTime = 0f;
            shortfallPhase = 0;
            shortfallPhaseElapsed = 0f;

            for (int i = 0; i < createdRuntimeAssets.Count; i++)
            {
                if (createdRuntimeAssets[i] != null)
                {
                    Destroy(createdRuntimeAssets[i]);
                }
            }
            createdRuntimeAssets.Clear();
        }

        public void RefreshHudVisibility()
        {
            if (!isPlaying || hudCanvasObj == null) return;
            bool reportVisible = isReportVisibleProvider != null && isReportVisibleProvider();
            hudCanvasObj.SetActive(!reportVisible);
            if (hudToggleReportBtnLabel != null)
            {
                hudToggleReportBtnLabel.text = reportVisible ? "3D 컷신 보기" : "엔딩 리포트";
            }
        }

        private void Update()
        {
            if (!isPlaying || endingCamera == null) return;

            RefreshHudVisibility();

            bool reportVisible = isReportVisibleProvider != null && isReportVisibleProvider();
            if (!reportVisible)
            {
                HandleCinematicHotkeys();
            }

            float dt = Time.unscaledDeltaTime;
            if (cinematicRevealLeadRemaining > 0f)
            {
                cinematicRevealLeadRemaining = Mathf.Max(0f, cinematicRevealLeadRemaining - dt);
            }

            UpdateEndingBgm(dt);

            switch (activeEndingType)
            {
                case StoreEndingType.NormalEnding1_SuccessLowStress:
                    UpdateBillionaireCamera(dt);
                    break;

                case StoreEndingType.NormalEnding2_SuccessHighStress:
                    UpdateLonelyPenthouseCamera(dt);
                    break;

                case StoreEndingType.BadEnding1_TargetShortfall:
                    UpdateTargetShortfall(dt);
                    break;

                case StoreEndingType.BadEnding2_StressOverflow:
                    UpdateBombTerror(dt);
                    break;

                case StoreEndingType.BadEnding3_Arsonist:
                    UpdateArsonFire(dt);
                    break;
            }
        }

        private void LateUpdate()
        {
            if (!isPlaying) return;
            if (activeEndingType == StoreEndingType.NormalEnding1_SuccessLowStress)
            {
                ApplyBillionaireDance2LateUpdatePose();
                return;
            }
            if (activeEndingType == StoreEndingType.NormalEnding2_SuccessHighStress)
            {
                ApplyLonelySlumpLateUpdatePose();
                return;
            }
            if (activeEndingType == StoreEndingType.BadEnding1_TargetShortfall && shortfallPhase >= 3)
            {
                KeepShortfallFallenBossAboveFloor();
                // 쓰러짐 애니메이션(Death_FallForwards, ~2.93초)이 완전히 정지할 때까지 실제 가슴/상체 본 좌표에 피와 카메라 앵커를 정확히 동기화
                if (shortfallPhase == 3 || (shortfallPhase == 4 && shortfallPhaseElapsed < 1.5f))
                {
                    AnchorFallenBodyCenterFromBones();
                }
            }
        }

        private void HandleCinematicHotkeys()
        {
            Keyboard kb = Keyboard.current;
            if (kb == null) return;

            if (kb.spaceKey.wasPressedThisFrame)
            {
                autoPlayCinematic = !autoPlayCinematic;
                if (autoPlayCinematic) manualShotIndex = 0;
            }
            else if (kb.digit1Key.wasPressedThisFrame)
            {
                autoPlayCinematic = false;
                manualShotIndex = 1;
            }
            else if (kb.digit2Key.wasPressedThisFrame)
            {
                autoPlayCinematic = false;
                manualShotIndex = 2;
            }
            else if (kb.digit3Key.wasPressedThisFrame)
            {
                autoPlayCinematic = false;
                manualShotIndex = 3;
            }
            else if (activeEndingType == StoreEndingType.BadEnding2_StressOverflow && kb.rKey.wasPressedThisFrame)
            {
                cinematicRevealLeadRemaining = 0f;
                RestartBombSequence();
            }
            else if (activeEndingType == StoreEndingType.BadEnding1_TargetShortfall && kb.rKey.wasPressedThisFrame)
            {
                cinematicRevealLeadRemaining = 0f;
                RestartShortfallSequence();
            }
        }

        // =========================================================================
        // 1. 진엔딩: 억만장자 펜트하우스 (NormalEnding1_SuccessLowStress)
        // =========================================================================

        private void BuildBillionairePenthouseStage()
        {
            Transform roomRoot = MakeGroup("EndingRoom_Billionaire", stageRoot.transform).transform;
            roomRoot.position = BillionaireRoomOrigin;

            Shader urpLit = ResolveUrpLitShader();
            Texture2D marbleTex = CreateProceduralMarbleTexture();
            Material matMarbleFloor = CreateRuntimeMat(urpLit, Color.white, 0.05f, 0.72f);
            matMarbleFloor.SetTexture("_BaseMap", marbleTex);
            matMarbleFloor.SetTextureScale("_BaseMap", new Vector2(5f, 4.5f));

            Material matMarbleWhite = CreateRuntimeMat(urpLit, new Color(0.97f, 0.96f, 0.94f, 1f), 0.04f, 0.65f);
            Material matWallIvory = CreateRuntimeMat(urpLit, new Color(0.98f, 0.96f, 0.91f, 1f), 0.0f, 0.25f);
            Material matWallTrim = CreateRuntimeMat(urpLit, new Color(0.93f, 0.90f, 0.83f, 1f), 0.05f, 0.35f);
            Material matGold24K = CreateRuntimeMat(urpLit, new Color(1.00f, 0.84f, 0.24f, 1f), 0.82f, 0.88f, new Color(0.28f, 0.19f, 0.02f));
            Material matGoldBrushed = CreateRuntimeMat(urpLit, new Color(1.00f, 0.82f, 0.26f, 1f), 0.76f, 0.76f, new Color(0.18f, 0.12f, 0.02f));
            Material matVelvetRed = CreateRuntimeMat(urpLit, new Color(0.62f, 0.08f, 0.11f, 1f), 0.0f, 0.18f);
            Material matCarpetGold = CreateRuntimeMat(urpLit, new Color(0.90f, 0.72f, 0.24f, 1f), 0.45f, 0.45f);
            Material matWindowGlow = CreateRuntimeMat(urpLit, new Color(1.00f, 0.97f, 0.88f, 1f), 0f, 0.4f, new Color(1.0f, 0.96f, 0.85f) * 1.85f);
            Material matChandelierGlow = CreateRuntimeMat(urpLit, new Color(1.00f, 0.95f, 0.80f, 1f), 0f, 0.4f, new Color(1.0f, 0.92f, 0.72f) * 2.5f);

            // 1. 밝은 럭셔리 대리석 룸 + 아치형 채광 창문 + 단상 + 레드 카펫 + 샹들리에
            Transform arch = MakeGroup("01_BrightLuxuryRoom", roomRoot).transform;
            const float roomW = 12.0f;
            const float roomD = 10.0f;
            const float roomH = 4.6f;

            MakeBox("Floor_Marble", arch, new Vector3(0f, -0.05f, 0f), new Vector3(roomW, 0.10f, roomD), matMarbleFloor);
            MakeBox("Ceiling_Ivory", arch, new Vector3(0f, roomH + 0.05f, 0f), new Vector3(roomW, 0.10f, roomD), matWallIvory);
            MakeBox("Wall_Back", arch, new Vector3(0f, roomH * 0.5f, roomD * 0.5f), new Vector3(roomW, roomH, 0.24f), matWallIvory);
            MakeBox("Wall_Front", arch, new Vector3(0f, roomH * 0.5f, -6.5f), new Vector3(roomW, roomH, 0.24f), matWallIvory);
            MakeBox("Wall_Left", arch, new Vector3(-roomW * 0.5f, roomH * 0.5f, -0.75f), new Vector3(0.24f, roomH, roomD + 1.5f), matWallIvory);
            MakeBox("Wall_Right", arch, new Vector3(roomW * 0.5f, roomH * 0.5f, -0.75f), new Vector3(0.24f, roomH, roomD + 1.5f), matWallIvory);
            MakeBox("Floor_Marble_FrontExt", arch, new Vector3(0f, -0.05f, -5.75f), new Vector3(roomW, 0.10f, 1.6f), matMarbleFloor);
            MakeBox("Ceiling_Ivory_FrontExt", arch, new Vector3(0f, roomH + 0.05f, -5.75f), new Vector3(roomW, 0.10f, 1.6f), matWallIvory);

            MakeBox("Molding_Back", arch, new Vector3(0f, roomH - 0.10f, roomD * 0.5f - 0.14f), new Vector3(roomW, 0.14f, 0.08f), matGoldBrushed);
            MakeBox("Molding_Left", arch, new Vector3(-roomW * 0.5f + 0.14f, roomH - 0.10f, 0f), new Vector3(0.08f, 0.14f, roomD), matGoldBrushed);
            MakeBox("Molding_Right", arch, new Vector3(roomW * 0.5f - 0.14f, roomH - 0.10f, 0f), new Vector3(0.08f, 0.14f, roomD), matGoldBrushed);
            MakeBox("Baseboard_Back", arch, new Vector3(0f, 0.12f, roomD * 0.5f - 0.14f), new Vector3(roomW, 0.24f, 0.08f), matWallTrim);
            MakeBox("Baseboard_Left", arch, new Vector3(-roomW * 0.5f + 0.14f, 0.12f, 0f), new Vector3(0.08f, 0.24f, roomD), matWallTrim);
            MakeBox("Baseboard_Right", arch, new Vector3(roomW * 0.5f - 0.14f, 0.12f, 0f), new Vector3(0.08f, 0.24f, roomD), matWallTrim);

            float[] backWinX = { -3.5f, 0f, 3.5f };
            for (int i = 0; i < backWinX.Length; i++)
            {
                Transform win = MakeGroup("SunlitWindow_Back_" + i, arch).transform;
                win.localPosition = new Vector3(backWinX[i], 2.35f, roomD * 0.5f - 0.15f);
                MakeBox("GlowPane", win, Vector3.zero, new Vector3(2.10f, 3.10f, 0.04f), matWindowGlow);
                MakeBox("Frame_L", win, new Vector3(-1.08f, 0f, -0.03f), new Vector3(0.10f, 3.24f, 0.10f), matGoldBrushed);
                MakeBox("Frame_R", win, new Vector3(1.08f, 0f, -0.03f), new Vector3(0.10f, 3.24f, 0.10f), matGoldBrushed);
                MakeBox("Frame_T", win, new Vector3(0f, 1.58f, -0.03f), new Vector3(2.26f, 0.12f, 0.10f), matGoldBrushed);
                MakeBox("Frame_B", win, new Vector3(0f, -1.58f, -0.03f), new Vector3(2.26f, 0.12f, 0.12f), matGoldBrushed);
                MakeBox("Mullion_V", win, new Vector3(0f, 0f, -0.03f), new Vector3(0.05f, 3.10f, 0.06f), matWallIvory);
                MakeBox("Mullion_H", win, new Vector3(0f, 0.35f, -0.03f), new Vector3(2.10f, 0.05f, 0.06f), matWallIvory);
            }

            float[] sideWinZ = { -1.4f, 1.8f };
            for (int z = 0; z < sideWinZ.Length; z++)
            {
                for (int s = 0; s < 2; s++)
                {
                    float side = s == 0 ? -1f : 1f;
                    Transform sw = MakeGroup("SunlitWindow_Side", arch).transform;
                    sw.localPosition = new Vector3(side * (roomW * 0.5f - 0.15f), 2.35f, sideWinZ[z]);
                    MakeBox("GlowPane", sw, Vector3.zero, new Vector3(0.04f, 2.90f, 1.90f), matWindowGlow);
                    MakeBox("Frame_T", sw, new Vector3(-side * 0.03f, 1.48f, 0f), new Vector3(0.10f, 0.10f, 2.04f), matGoldBrushed);
                    MakeBox("Frame_B", sw, new Vector3(-side * 0.03f, -1.48f, 0f), new Vector3(0.10f, 0.10f, 2.04f), matGoldBrushed);
                }
            }

            float[] colX = { -5.1f, -1.85f, 1.85f, 5.1f };
            for (int i = 0; i < colX.Length; i++)
            {
                Transform col = MakeGroup("MarbleColumn_" + i, arch).transform;
                col.localPosition = new Vector3(colX[i], 0f, 4.45f);
                MakeBox("Base", col, new Vector3(0f, 0.14f, 0f), new Vector3(0.56f, 0.28f, 0.56f), matMarbleWhite);
                MakeBox("BaseGoldRing", col, new Vector3(0f, 0.30f, 0f), new Vector3(0.50f, 0.06f, 0.50f), matGold24K);
                MakeCyl("Shaft", col, new Vector3(0f, roomH * 0.5f, 0f), new Vector3(0.38f, roomH * 0.44f, 0.38f), matMarbleWhite);
                MakeBox("CapGoldRing", col, new Vector3(0f, roomH - 0.30f, 0f), new Vector3(0.50f, 0.07f, 0.50f), matGold24K);
                MakeBox("Cap", col, new Vector3(0f, roomH - 0.14f, 0f), new Vector3(0.58f, 0.26f, 0.58f), matMarbleWhite);
            }

            MakeBox("Carpet_GoldBorder", arch, new Vector3(0f, 0.008f, -1.55f), new Vector3(2.80f, 0.016f, 5.40f), matCarpetGold);
            MakeBox("Carpet_RedVelvet", arch, new Vector3(0f, 0.012f, -1.55f), new Vector3(2.44f, 0.016f, 5.10f), matVelvetRed);

            const float daisTopY = 0.34f;
            Transform dais = MakeGroup("RoyalDais", arch).transform;
            MakeBox("Step1_Marble", dais, new Vector3(0f, 0.085f, 1.50f), new Vector3(4.90f, 0.17f, 3.20f), matMarbleWhite);
            MakeBox("Step1_GoldTrim", dais, new Vector3(0f, 0.165f, 1.50f), new Vector3(4.94f, 0.03f, 3.24f), matGold24K);
            MakeBox("Step2_Marble", dais, new Vector3(0f, 0.255f, 1.60f), new Vector3(4.25f, 0.17f, 2.55f), matMarbleWhite);
            MakeBox("Step2_GoldTrim", dais, new Vector3(0f, 0.335f, 1.60f), new Vector3(4.29f, 0.03f, 2.59f), matGold24K);
            MakeBox("Step2_Carpet", dais, new Vector3(0f, 0.348f, 1.55f), new Vector3(3.75f, 0.014f, 2.15f), matVelvetRed);

            Transform chand = MakeGroup("GrandChandelier", arch).transform;
            chand.localPosition = new Vector3(0f, roomH, 1.15f);
            MakeCyl("Chain", chand, new Vector3(0f, -0.45f, 0f), new Vector3(0.06f, 0.45f, 0.06f), matGold24K);
            MakeCyl("UpperRing", chand, new Vector3(0f, -0.92f, 0f), new Vector3(1.15f, 0.035f, 1.15f), matGold24K);
            MakeCyl("LowerRing", chand, new Vector3(0f, -1.24f, 0f), new Vector3(1.65f, 0.04f, 1.65f), matGold24K);
            MakeSphere("CenterCrystal", chand, new Vector3(0f, -1.42f, 0f), new Vector3(0.24f, 0.30f, 0.24f), matChandelierGlow);
            for (int b = 0; b < 8; b++)
            {
                float ang = b * 45f * Mathf.Deg2Rad;
                Vector3 bp = new Vector3(Mathf.Cos(ang) * 0.78f, -1.16f, Mathf.Sin(ang) * 0.78f);
                MakeCyl("CandleStem_" + b, chand, bp + new Vector3(0f, -0.05f, 0f), new Vector3(0.03f, 0.08f, 0.03f), matGold24K);
                MakeSphere("Bulb_" + b, chand, bp + new Vector3(0f, 0.07f, 0f), new Vector3(0.11f, 0.15f, 0.11f), matChandelierGlow);
            }

            // 2. 황금 의자 2개(배경 배치) + 축하 테이블
            Transform thronesGroup = MakeGroup("02_GoldenThrones", roomRoot).transform;
            BuildGoldenThrone(thronesGroup, "GoldenThrone_Player", new Vector3(-1.32f, daisTopY, 2.02f), 168f, matGold24K, matVelvetRed);
            BuildGoldenThrone(thronesGroup, "GoldenThrone_Employee", new Vector3(1.32f, daisTopY, 2.02f), 192f, matGold24K, matVelvetRed);
            BuildCelebrationTable(thronesGroup, new Vector3(0f, daisTopY, 1.92f), matGold24K, matMarbleWhite);

            // 3. 실제 프로젝트 캐릭터(man_casual 사장님 & man_paramedic 알바생) 단상 앞 스탠딩 배치 — 머니건 쏘기 & 댄스 2종 교차 연출
            Transform charGroup = MakeGroup("03_Characters", roomRoot).transform;
            billionairePerformers.Clear();
            billionaireMoneyBills.Clear();
            billionaireNextBillPoolIdx = 0;
            billionaireAnimElapsed = 0f;
            billionaireActivePerformanceMode = 0;

            Material matMoneyGunRed = CreateRuntimeMat(urpLit, new Color(0.86f, 0.09f, 0.12f, 1f), 0.35f, 0.72f);
            Material matMoneyGunGrip = CreateRuntimeMat(urpLit, new Color(0.11f, 0.12f, 0.14f, 1f), 0.25f, 0.45f);
            Texture2D billTex = CreateProceduralGreenBillTopTexture();
            Material matFlyingBill = CreateRuntimeMat(urpLit, new Color(0.84f, 0.98f, 0.78f, 1f), 0f, 0.18f);
            matFlyingBill.SetTexture("_BaseMap", billTex);

            SpawnBillionaireStandingPerformer(
                charGroup,
                "Billionaire_Player",
                new Vector3(-0.92f, daisTopY + 0.015f, 0.88f),
                172f,
                isEmployee: false,
                grooveOffset: 0f,
                matMoneyGunRed,
                matGold24K,
                matMoneyGunGrip,
                matFlyingBill,
                urpLit);

            SpawnBillionaireStandingPerformer(
                charGroup,
                "Billionaire_Employee",
                new Vector3(0.92f, daisTopY + 0.015f, 0.88f),
                188f,
                isEmployee: true,
                grooveOffset: 0.22f,
                matMoneyGunRed,
                matGold24K,
                matMoneyGunGrip,
                matFlyingBill,
                urpLit);

            BuildBillionaireMoneyBillPool(roomRoot, matFlyingBill);

            // 4. 금괴 피라미드 & 금화 더미 (임포트된 Medieval_Gold & Devtoid Gold Coins)
            BuildGoldMountains(roomRoot, daisTopY, matGold24K);

            // 5. 뒤쪽 금괴보다 높게 쌓인 초록색 지폐 다발 타워 + 흩어진 지폐 다발
            BuildGreenCashTowers(roomRoot, daisTopY, urpLit);

            // 6. 화사한 황금빛 조명 + ReflectionProbe
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(1.00f, 0.97f, 0.90f);
            RenderSettings.ambientEquatorColor = new Color(0.95f, 0.88f, 0.74f);
            RenderSettings.ambientGroundColor = new Color(0.75f, 0.65f, 0.45f);
            RenderSettings.ambientIntensity = 1.25f;
            RenderSettings.fog = false;

            SetSceneDirectionalLights(new Vector3(42f, 155f, 0f), new Color(1.00f, 0.95f, 0.84f), 1.35f, LightShadows.Soft);

            Transform lightGroup = MakeGroup("06_Lighting", roomRoot).transform;
            CreateLocalPointLight(lightGroup, "Light_ChandelierMain", new Vector3(0f, 3.25f, 1.15f), new Color(1.0f, 0.94f, 0.80f), 14f, 5.5f);
            CreateLocalPointLight(lightGroup, "Light_FrontFill", new Vector3(0f, 3.10f, -2.50f), new Color(1.0f, 0.98f, 0.94f), 12f, 3.8f);
            CreateLocalPointLight(lightGroup, "Light_GoldLeft", new Vector3(-3.60f, 2.65f, 0.90f), new Color(1.0f, 0.90f, 0.65f), 9f, 3.6f);
            CreateLocalPointLight(lightGroup, "Light_GoldRight", new Vector3(3.60f, 2.65f, 0.90f), new Color(1.0f, 0.90f, 0.65f), 9f, 3.6f);
            CreateLocalPointLight(lightGroup, "Light_WindowBounce", new Vector3(0f, 2.40f, 3.80f), new Color(1.0f, 0.97f, 0.88f), 10f, 3.4f);

            GameObject probeObj = new GameObject("ReflectionProbe_GoldShine");
            probeObj.transform.SetParent(lightGroup, false);
            probeObj.transform.localPosition = new Vector3(0f, 2.1f, 0.8f);
            ReflectionProbe probe = probeObj.AddComponent<ReflectionProbe>();
            probe.mode = ReflectionProbeMode.Realtime;
            probe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
            probe.size = new Vector3(13f, 5.5f, 11f);
            probe.intensity = 1.35f;
            probe.resolution = 256;
            probe.RenderProbe();

            // 7. 카메라 샷 좌표 설정 (스탠딩 머니건 + 댄스 2종 전신과 흩날리는 지폐 폭포가 한눈에 들어오는 구도)
            bWideStart = BillionaireRoomOrigin + new Vector3(-2.15f, 1.55f, -4.45f);
            bWideEnd = BillionaireRoomOrigin + new Vector3(2.15f, 2.25f, -4.25f);
            bLookTarget = BillionaireRoomOrigin + new Vector3(0f, 1.38f, 0.95f);
            bLowAnglePos = BillionaireRoomOrigin + new Vector3(0.0f, 0.85f, -3.45f);
            bCloseUpPos = BillionaireRoomOrigin + new Vector3(0.0f, 1.65f, -2.15f);

            endingCamera.clearFlags = CameraClearFlags.SolidColor;
            endingCamera.backgroundColor = new Color(0.95f, 0.92f, 0.84f, 1f);
            endingCamera.fieldOfView = 46f;
            endingCamera.transform.position = bWideStart;
            endingCamera.transform.LookAt(bLookTarget);
        }

        private void UpdateBillionaireCamera(float dt)
        {
            billionaireAnimElapsed += dt;
            UpdateBillionairePerformances(dt);
            UpdateBillionaireFlyingBills(dt);

            if (autoPlayCinematic)
            {
                cinematicElapsed += dt;
                float pingPong = Mathf.PingPong(cinematicElapsed / 10f, 1f);
                float smoothT = Mathf.SmoothStep(0f, 1f, pingPong);
                Vector3 pos = Vector3.Lerp(bWideStart, bWideEnd, smoothT);
                pos.z -= Mathf.Sin(smoothT * Mathf.PI) * 0.45f;
                endingCamera.transform.position = pos;
                endingCamera.transform.LookAt(bLookTarget);
            }
            else if (manualShotIndex > 0)
            {
                Vector3 targetPos = bWideEnd;
                Vector3 targetLook = bLookTarget;
                if (manualShotIndex == 1)
                {
                    targetPos = BillionaireRoomOrigin + new Vector3(0f, 2.15f, -4.65f);
                    targetLook = BillionaireRoomOrigin + new Vector3(0f, 1.35f, 0.95f);
                }
                else if (manualShotIndex == 2)
                {
                    targetPos = bLowAnglePos;
                    targetLook = BillionaireRoomOrigin + new Vector3(0f, 1.42f, 0.95f);
                }
                else if (manualShotIndex == 3)
                {
                    targetPos = bCloseUpPos;
                    targetLook = BillionaireRoomOrigin + new Vector3(0f, 1.48f, 0.95f);
                }

                endingCamera.transform.position = Vector3.Lerp(endingCamera.transform.position, targetPos, dt * 4.5f);
                Quaternion targetRot = Quaternion.LookRotation((targetLook - endingCamera.transform.position).normalized, Vector3.up);
                endingCamera.transform.rotation = Quaternion.Slerp(endingCamera.transform.rotation, targetRot, dt * 4.5f);
            }
        }

        // =========================================================================
        // 1-B. 노말엔딩 2: 고스트레스 외로운 억만장자 (NormalEnding2_SuccessHighStress)
        //      7일차 목표 달성 + 스트레스 60 이상 → 어두운 펜트하우스, 나만 비추는 스포트라이트,
        //      알바 없는 빈 철제 의자 및 바닥 핏자국 다잉메시지("너혼자 잘먹고 잘살아라")
        // =========================================================================

        private void BuildLonelyHighStressPenthouseStage()
        {
            lonelyPlayerAnim = null;
            lonelyPlayerAnimator = null;
            lonelyPoseElapsed = 0f;

            Transform roomRoot = MakeGroup("EndingRoom_LonelyHighStress", stageRoot.transform).transform;
            roomRoot.position = BillionaireRoomOrigin;

            Shader urpLit = ResolveUrpLitShader();
            Texture2D marbleTex = CreateProceduralMarbleTexture();
            Material matDarkMarbleFloor = CreateRuntimeMat(urpLit, new Color(0.28f, 0.29f, 0.32f, 1f), 0.02f, 0.28f);
            matDarkMarbleFloor.SetTexture("_BaseMap", marbleTex);
            matDarkMarbleFloor.SetTextureScale("_BaseMap", new Vector2(5f, 4.5f));

            // 우측 다잉메시지 대리석은 무광(smoothness 0.14)으로 낮춰 조명 난반사 없이 어둠과 핏자국 대비 극대화
            Material matColdMarble = CreateRuntimeMat(urpLit, new Color(0.42f, 0.43f, 0.46f, 1f), 0.02f, 0.14f);
            Material matDarkWall = CreateRuntimeMat(urpLit, new Color(0.11f, 0.12f, 0.15f, 1f), 0.0f, 0.12f);
            Material matDarkTrim = CreateRuntimeMat(urpLit, new Color(0.10f, 0.10f, 0.12f, 1f), 0.04f, 0.18f);
            Material matMutedGold = CreateRuntimeMat(urpLit, new Color(0.46f, 0.36f, 0.12f, 1f), 0.52f, 0.34f);
            Material matMutedGoldBrushed = CreateRuntimeMat(urpLit, new Color(0.32f, 0.26f, 0.10f, 1f), 0.45f, 0.28f);
            Material matDarkVelvetRed = CreateRuntimeMat(urpLit, new Color(0.18f, 0.025f, 0.035f, 1f), 0.0f, 0.12f);
            Material matCarpetGold = CreateRuntimeMat(urpLit, new Color(0.30f, 0.23f, 0.09f, 1f), 0.25f, 0.22f);
            Material matNightWindow = CreateRuntimeMat(urpLit, new Color(0.015f, 0.018f, 0.03f, 1f), 0.05f, 0.40f);
            Material matDeadBulb = CreateRuntimeMat(urpLit, new Color(0.10f, 0.11f, 0.13f, 1f), 0.05f, 0.30f);
            Material matColdIron = CreateRuntimeMat(urpLit, new Color(0.24f, 0.26f, 0.30f, 1f), 0.72f, 0.46f);
            Material matRustSteel = CreateRuntimeMat(urpLit, new Color(0.15f, 0.16f, 0.19f, 1f), 0.62f, 0.32f);

            // 1. 진엔딩과 동일한 대리석 룸 구조 — 칠흑같이 어둡고 불 꺼진 야간 분위기
            Transform arch = MakeGroup("01_DarkLonelyRoom", roomRoot).transform;
            const float roomW = 12.0f;
            const float roomD = 10.0f;
            const float roomH = 4.6f;

            MakeBox("Floor_Marble", arch, new Vector3(0f, -0.05f, 0f), new Vector3(roomW, 0.10f, roomD), matDarkMarbleFloor);
            MakeBox("Ceiling_Dark", arch, new Vector3(0f, roomH + 0.05f, 0f), new Vector3(roomW, 0.10f, roomD), matDarkWall);
            MakeBox("Wall_Back", arch, new Vector3(0f, roomH * 0.5f, roomD * 0.5f), new Vector3(roomW, roomH, 0.24f), matDarkWall);
            MakeBox("Wall_Front", arch, new Vector3(0f, roomH * 0.5f, -6.5f), new Vector3(roomW, roomH, 0.24f), matDarkWall);
            MakeBox("Wall_Left", arch, new Vector3(-roomW * 0.5f, roomH * 0.5f, -0.75f), new Vector3(0.24f, roomH, roomD + 1.5f), matDarkWall);
            MakeBox("Wall_Right", arch, new Vector3(roomW * 0.5f, roomH * 0.5f, -0.75f), new Vector3(0.24f, roomH, roomD + 1.5f), matDarkWall);
            MakeBox("Floor_Marble_FrontExt", arch, new Vector3(0f, -0.05f, -5.75f), new Vector3(roomW, 0.10f, 1.6f), matDarkMarbleFloor);
            MakeBox("Ceiling_Dark_FrontExt", arch, new Vector3(0f, roomH + 0.05f, -5.75f), new Vector3(roomW, 0.10f, 1.6f), matDarkWall);

            MakeBox("Molding_Back", arch, new Vector3(0f, roomH - 0.10f, roomD * 0.5f - 0.14f), new Vector3(roomW, 0.14f, 0.08f), matMutedGoldBrushed);
            MakeBox("Molding_Left", arch, new Vector3(-roomW * 0.5f + 0.14f, roomH - 0.10f, 0f), new Vector3(0.08f, 0.14f, roomD), matMutedGoldBrushed);
            MakeBox("Molding_Right", arch, new Vector3(roomW * 0.5f - 0.14f, roomH - 0.10f, 0f), new Vector3(0.08f, 0.14f, roomD), matMutedGoldBrushed);
            MakeBox("Baseboard_Back", arch, new Vector3(0f, 0.12f, roomD * 0.5f - 0.14f), new Vector3(roomW, 0.24f, 0.08f), matDarkTrim);
            MakeBox("Baseboard_Left", arch, new Vector3(-roomW * 0.5f + 0.14f, 0.12f, 0f), new Vector3(0.08f, 0.24f, roomD), matDarkTrim);
            MakeBox("Baseboard_Right", arch, new Vector3(roomW * 0.5f - 0.14f, 0.12f, 0f), new Vector3(0.08f, 0.24f, roomD), matDarkTrim);

            float[] backWinX = { -3.5f, 0f, 3.5f };
            for (int i = 0; i < backWinX.Length; i++)
            {
                Transform win = MakeGroup("NightWindow_Back_" + i, arch).transform;
                win.localPosition = new Vector3(backWinX[i], 2.35f, roomD * 0.5f - 0.15f);
                MakeBox("DarkPane", win, Vector3.zero, new Vector3(2.10f, 3.10f, 0.04f), matNightWindow);
                MakeBox("Frame_L", win, new Vector3(-1.08f, 0f, -0.03f), new Vector3(0.10f, 3.24f, 0.10f), matMutedGoldBrushed);
                MakeBox("Frame_R", win, new Vector3(1.08f, 0f, -0.03f), new Vector3(0.10f, 3.24f, 0.10f), matMutedGoldBrushed);
                MakeBox("Frame_T", win, new Vector3(0f, 1.58f, -0.03f), new Vector3(2.26f, 0.12f, 0.10f), matMutedGoldBrushed);
                MakeBox("Frame_B", win, new Vector3(0f, -1.58f, -0.03f), new Vector3(2.26f, 0.12f, 0.12f), matMutedGoldBrushed);
                MakeBox("Mullion_V", win, new Vector3(0f, 0f, -0.03f), new Vector3(0.05f, 3.10f, 0.06f), matDarkTrim);
                MakeBox("Mullion_H", win, new Vector3(0f, 0.35f, -0.03f), new Vector3(2.10f, 0.05f, 0.06f), matDarkTrim);
            }

            float[] sideWinZ = { -1.4f, 1.8f };
            for (int z = 0; z < sideWinZ.Length; z++)
            {
                for (int s = 0; s < 2; s++)
                {
                    float side = s == 0 ? -1f : 1f;
                    Transform sw = MakeGroup("NightWindow_Side", arch).transform;
                    sw.localPosition = new Vector3(side * (roomW * 0.5f - 0.15f), 2.35f, sideWinZ[z]);
                    MakeBox("DarkPane", sw, Vector3.zero, new Vector3(0.04f, 2.90f, 1.90f), matNightWindow);
                    MakeBox("Frame_T", sw, new Vector3(-side * 0.03f, 1.48f, 0f), new Vector3(0.10f, 0.10f, 2.04f), matMutedGoldBrushed);
                    MakeBox("Frame_B", sw, new Vector3(-side * 0.03f, -1.48f, 0f), new Vector3(0.10f, 0.10f, 2.04f), matMutedGoldBrushed);
                }
            }

            float[] colX = { -5.1f, -1.85f, 1.85f, 5.1f };
            for (int i = 0; i < colX.Length; i++)
            {
                Transform col = MakeGroup("MarbleColumn_" + i, arch).transform;
                col.localPosition = new Vector3(colX[i], 0f, 4.45f);
                MakeBox("Base", col, new Vector3(0f, 0.14f, 0f), new Vector3(0.56f, 0.28f, 0.56f), matColdMarble);
                MakeBox("BaseGoldRing", col, new Vector3(0f, 0.30f, 0f), new Vector3(0.50f, 0.06f, 0.50f), matMutedGold);
                MakeCyl("Shaft", col, new Vector3(0f, roomH * 0.5f, 0f), new Vector3(0.38f, roomH * 0.44f, 0.38f), matColdMarble);
                MakeBox("CapGoldRing", col, new Vector3(0f, roomH - 0.30f, 0f), new Vector3(0.50f, 0.07f, 0.50f), matMutedGold);
                MakeBox("Cap", col, new Vector3(0f, roomH - 0.14f, 0f), new Vector3(0.58f, 0.26f, 0.58f), matColdMarble);
            }

            MakeBox("Carpet_GoldBorder", arch, new Vector3(0f, 0.008f, -1.55f), new Vector3(2.80f, 0.016f, 5.40f), matCarpetGold);
            MakeBox("Carpet_RedVelvet", arch, new Vector3(0f, 0.012f, -1.55f), new Vector3(2.44f, 0.016f, 5.10f), matDarkVelvetRed);

            // 단상: 우측(빈 철제 의자 쪽)은 붉은 카펫을 걷어내 차가운 대리석 위로 핏자국 다잉메시지가 선명히 대비되게 구성
            const float daisTopY = 0.34f;
            Transform dais = MakeGroup("RoyalDais", arch).transform;
            MakeBox("Step1_Marble", dais, new Vector3(0f, 0.085f, 1.50f), new Vector3(4.90f, 0.17f, 3.20f), matColdMarble);
            MakeBox("Step1_GoldTrim", dais, new Vector3(0f, 0.165f, 1.50f), new Vector3(4.94f, 0.03f, 3.24f), matMutedGold);
            MakeBox("Step2_Marble", dais, new Vector3(0f, 0.255f, 1.60f), new Vector3(4.25f, 0.17f, 2.55f), matColdMarble);
            MakeBox("Step2_GoldTrim", dais, new Vector3(0f, 0.335f, 1.60f), new Vector3(4.29f, 0.03f, 2.59f), matMutedGold);
            MakeBox("Step2_Carpet_LeftOnly", dais, new Vector3(-0.98f, 0.348f, 1.55f), new Vector3(1.88f, 0.014f, 2.15f), matDarkVelvetRed);

            // 불 꺼진 샹들리에
            Transform chand = MakeGroup("UnlitChandelier", arch).transform;
            chand.localPosition = new Vector3(0f, roomH, 1.15f);
            MakeCyl("Chain", chand, new Vector3(0f, -0.45f, 0f), new Vector3(0.06f, 0.45f, 0.06f), matMutedGoldBrushed);
            MakeCyl("UpperRing", chand, new Vector3(0f, -0.92f, 0f), new Vector3(1.15f, 0.035f, 1.15f), matMutedGoldBrushed);
            MakeCyl("LowerRing", chand, new Vector3(0f, -1.24f, 0f), new Vector3(1.65f, 0.04f, 1.65f), matMutedGoldBrushed);
            MakeSphere("CenterCrystal", chand, new Vector3(0f, -1.42f, 0f), new Vector3(0.24f, 0.30f, 0.24f), matDeadBulb);
            for (int b = 0; b < 8; b++)
            {
                float ang = b * 45f * Mathf.Deg2Rad;
                Vector3 bp = new Vector3(Mathf.Cos(ang) * 0.78f, -1.16f, Mathf.Sin(ang) * 0.78f);
                MakeCyl("CandleStem_" + b, chand, bp + new Vector3(0f, -0.05f, 0f), new Vector3(0.03f, 0.08f, 0.03f), matMutedGoldBrushed);
                MakeSphere("Bulb_" + b, chand, bp + new Vector3(0f, 0.07f, 0f), new Vector3(0.11f, 0.15f, 0.11f), matDeadBulb);
            }

            // 2. 좌측: 내 황금 의자 / 우측(알바 자리): 알바 없음 + 황금 의자 대신 차가운 빈 철제 의자 + 쓰러진 잔
            Transform seatsGroup = MakeGroup("02_LonelySeats", roomRoot).transform;
            BuildGoldenThrone(seatsGroup, "GoldenThrone_Player", new Vector3(-1.32f, daisTopY, 2.02f), 168f, matMutedGold, matDarkVelvetRed);
            BuildColdMetalChair(seatsGroup, "MetalChair_EmptyEmployee", new Vector3(1.26f, daisTopY, 1.94f), 206f, matColdIron, matRustSteel);
            BuildLonelySideTable(seatsGroup, new Vector3(0f, daisTopY, 1.92f), matMutedGold, matColdMarble);

            // 3. 빈 철제 의자 밑 불규칙한 핏자국 웅덩이·번짐 & 다잉메시지("너혼자 잘먹고 잘살아라")
            BuildBloodDyingMessageUnderChair(roomRoot, daisTopY, urpLit);

            // 4. 플레이어 혼자만 단상 좌측에 배치 — 외로워하는 모션(Lonely / Idle_HardDay + 어깨·고개 떨군 외로운 자세 보강)
            Transform charGroup = MakeGroup("03_LonelyPlayer", roomRoot).transform;
            Vector3 playerLocalPos = new Vector3(-0.92f, daisTopY + 0.015f, 0.90f);
            Vector3 playerWorldPos = charGroup.TransformPoint(playerLocalPos);
            Quaternion playerRot = Quaternion.Euler(0f, 166f, 0f);
            if (TrySpawnCustomizedRoleCharacter(
                    charGroup,
                    "LonelyBillionaire_Player",
                    playerWorldPos,
                    playerRot,
                    isEmployee: false,
                    fallbackPreferredNames: new[] { "man_casual", "man_business", "man_astronaut" },
                    out GameObject playerObj,
                    out lonelyPlayerAnim,
                    out Animator playerAnimator))
            {
                lonelyPlayerAnimator = playerAnimator;
                if (playerAnimator != null)
                {
                    playerAnimator.updateMode = AnimatorUpdateMode.UnscaledTime;
                    playerAnimator.Rebind();
                    int lonelyHash = Animator.StringToHash("Base Layer.Lonely");
                    if (playerAnimator.HasState(0, lonelyHash))
                    {
                        playerAnimator.Play(lonelyHash, 0, 0f);
                    }
                }
                ShowPreferredAnimation(lonelyPlayerAnim, NpcAnimationState.Lonely, NpcAnimationState.Wait);
                if (playerAnimator != null)
                {
                    playerAnimator.Update(0.05f);
                    Transform visualRoot = ResolveActorVisualRoot(playerObj.transform, playerAnimator);
                    GroundStandingCharacterToFloor(playerObj.transform, visualRoot, playerAnimator, playerWorldPos.y);
                }
            }

            // 5. 어둠 속에 잠긴 금괴 & 지폐 타워 (우측 단상 다잉메시지·공중 부유 소품 제거)
            BuildGoldMountains(roomRoot, daisTopY, matMutedGold, keepRightDaisClear: true);
            BuildGreenCashTowers(roomRoot, daisTopY, urpLit, keepRightDaisClear: true);

            // 6. 주변을 칠흑같이 어둡게 낮추고(스카이박스 반사 차단 + 방향광 0 + 극저 앰비언트), 나만 비추는 단독 스포트라이트 극대화!
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.008f, 0.009f, 0.013f, 1f);
            RenderSettings.ambientSkyColor = new Color(0.008f, 0.009f, 0.013f, 1f);
            RenderSettings.ambientEquatorColor = new Color(0.006f, 0.007f, 0.010f, 1f);
            RenderSettings.ambientGroundColor = new Color(0.004f, 0.004f, 0.006f, 1f);
            RenderSettings.ambientIntensity = 0.10f;
            RenderSettings.reflectionIntensity = 0.02f;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = new Color(0.006f, 0.007f, 0.011f);
            RenderSettings.fogDensity = 0.032f;

            SetSceneDirectionalLights(new Vector3(42f, 155f, 0f), new Color(0.10f, 0.12f, 0.18f), 0f, LightShadows.None);

            Transform lightGroup = MakeGroup("06_LonelyLighting", roomRoot).transform;

            // 나(플레이어)만 강하게 비추는 좁고 선명한 천장 단독 스포트라이트
            GameObject spotObj = new GameObject("SpotLight_LonelyPlayerOnly");
            spotObj.transform.SetParent(lightGroup, false);
            spotObj.transform.localPosition = new Vector3(-0.92f, 4.35f, 0.78f);
            Vector3 playerSpotTarget = roomRoot.TransformPoint(new Vector3(-0.92f, daisTopY + 0.55f, 0.90f));
            spotObj.transform.LookAt(playerSpotTarget);
            Light spot = spotObj.AddComponent<Light>();
            spot.type = LightType.Spot;
            spot.color = new Color(0.96f, 0.97f, 1.00f);
            spot.range = 6.2f;
            spot.spotAngle = 28f;
            spot.innerSpotAngle = 12f;
            spot.intensity = 95f;
            spot.shadows = LightShadows.Soft;

            // 플레이어 얼굴·어깨만 아주 좁은 반경으로 잡아주는 초근접 림 라이트 (방 주변에는 빛이 새지 않음)
            CreateLocalPointLight(lightGroup, "Light_PlayerCloseCatch", new Vector3(-0.92f, daisTopY + 1.52f, 0.42f), new Color(0.92f, 0.94f, 1.00f), 1.65f, 1.6f);

            // 천장에서 나에게만 떨어지는 은은한 볼류메트릭 빛기둥 원뿔(스포트라이트 시선 집중)
            BuildLonelySpotlightBeamCone(lightGroup, new Vector3(-0.92f, daisTopY + 2.02f, 0.88f));

            // 빈 철제 의자 윤곽만 어둠 속에서 희미하게 드러내는 극미세 후방 림 (바닥 주황 번짐 완전 제거)
            CreateLocalPointLight(lightGroup, "Light_EmptyChairHint", new Vector3(1.30f, daisTopY + 1.65f, 2.28f), new Color(0.55f, 0.60f, 0.72f), 2.10f, 0.55f);

            // 7. 카메라 샷 구성 (스포트라이트 속 혼자 서 있는 나 강조 → 어둠 속 빈 철제 의자 & 핏자국 다잉메시지 줌인)
            lWideStart = BillionaireRoomOrigin + new Vector3(-1.95f, 1.72f, -4.25f);
            lWideEnd = BillionaireRoomOrigin + new Vector3(1.55f, 1.98f, -3.90f);
            lWideLook = BillionaireRoomOrigin + new Vector3(-0.08f, 1.15f, 1.05f);

            lPlayerClosePos = BillionaireRoomOrigin + new Vector3(-1.38f, 1.70f, -1.55f);
            lPlayerCloseLook = BillionaireRoomOrigin + new Vector3(-0.92f, daisTopY + 1.12f, 0.90f);

            lMessageClosePos = BillionaireRoomOrigin + new Vector3(1.12f, daisTopY + 1.72f, -0.35f);
            lMessageCloseLook = BillionaireRoomOrigin + new Vector3(1.12f, daisTopY + 0.14f, 1.32f);

            endingCamera.clearFlags = CameraClearFlags.SolidColor;
            endingCamera.backgroundColor = new Color(0.005f, 0.006f, 0.010f, 1f);
            endingCamera.fieldOfView = 45f;
            endingCamera.transform.position = lWideStart;
            endingCamera.transform.LookAt(lWideLook);
        }

        private void BuildLonelySpotlightBeamCone(Transform parent, Vector3 localCenter)
        {
            Shader unlitShader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Transparent");
            if (unlitShader == null) return;

            Material beamMat = new Material(unlitShader) { name = "Runtime_LonelySpotBeam" };
            beamMat.SetColor("_BaseColor", new Color(0.88f, 0.92f, 1.00f, 0.045f));
            if (beamMat.HasProperty("_Color")) beamMat.SetColor("_Color", new Color(0.88f, 0.92f, 1.00f, 0.045f));
            if (beamMat.HasProperty("_Surface")) beamMat.SetFloat("_Surface", 1f);
            if (beamMat.HasProperty("_Blend")) beamMat.SetFloat("_Blend", 0f);
            if (beamMat.HasProperty("_SrcBlend")) beamMat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (beamMat.HasProperty("_DstBlend")) beamMat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            if (beamMat.HasProperty("_ZWrite")) beamMat.SetFloat("_ZWrite", 0f);
            beamMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            beamMat.renderQueue = (int)RenderQueue.Transparent;
            createdRuntimeAssets.Add(beamMat);

            GameObject beam = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            beam.name = "SpotlightBeamColumn";
            beam.transform.SetParent(parent, false);
            beam.transform.localPosition = localCenter;
            beam.transform.localRotation = Quaternion.identity;
            beam.transform.localScale = new Vector3(1.15f, 2.02f, 1.15f);
            Collider col = beam.GetComponent<Collider>();
            if (col != null) Destroy(col);
            Renderer r = beam.GetComponent<Renderer>();
            if (r != null)
            {
                r.sharedMaterial = beamMat;
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
            }
        }

        private void UpdateLonelyPenthouseCamera(float dt)
        {
            lonelyPoseElapsed += dt;
            if (lonelyPlayerAnim != null)
            {
                ShowPreferredAnimation(lonelyPlayerAnim, NpcAnimationState.Lonely, NpcAnimationState.Wait);
            }

            if (autoPlayCinematic)
            {
                cinematicElapsed += dt;
                // 0~7초: 스포트라이트 속 혼자 고개 숙인 나 & 어두운 펜트하우스 와이드 패닝
                // 7~13초: 어둠 속 빈 철제 의자 & 바닥 핏자국 다잉메시지("너혼자 잘먹고 잘살아라")로 줌인
                // 13~20초: 다시 단독 스포트라이트 속 나에게로 서서히 복귀
                float cycle = Mathf.Repeat(cinematicElapsed, 20f);
                Vector3 pos;
                Vector3 look;
                if (cycle < 7f)
                {
                    float t = Mathf.SmoothStep(0f, 1f, cycle / 7f);
                    pos = Vector3.Lerp(lWideStart, lWideEnd, t);
                    look = Vector3.Lerp(lWideLook + new Vector3(-0.42f, 0.08f, 0f), lWideLook + new Vector3(0.32f, -0.08f, 0.14f), t);
                }
                else if (cycle < 13f)
                {
                    float t = Mathf.SmoothStep(0f, 1f, (cycle - 7f) / 6f);
                    pos = Vector3.Lerp(lWideEnd, lMessageClosePos, t);
                    look = Vector3.Lerp(lWideLook + new Vector3(0.32f, -0.08f, 0.14f), lMessageCloseLook, t);
                }
                else
                {
                    float t = Mathf.SmoothStep(0f, 1f, (cycle - 13f) / 7f);
                    pos = Vector3.Lerp(lMessageClosePos, lWideStart, t);
                    look = Vector3.Lerp(lMessageCloseLook, lWideLook + new Vector3(-0.42f, 0.08f, 0f), t);
                }

                endingCamera.transform.position = pos;
                endingCamera.transform.LookAt(look);
            }
            else if (manualShotIndex > 0)
            {
                Vector3 targetPos = lWideStart;
                Vector3 targetLook = lWideLook;
                if (manualShotIndex == 1)
                {
                    targetPos = BillionaireRoomOrigin + new Vector3(0.05f, 1.92f, -4.45f);
                    targetLook = lWideLook;
                }
                else if (manualShotIndex == 2)
                {
                    targetPos = lPlayerClosePos;
                    targetLook = lPlayerCloseLook;
                }
                else if (manualShotIndex == 3)
                {
                    targetPos = lMessageClosePos;
                    targetLook = lMessageCloseLook;
                }

                endingCamera.transform.position = Vector3.Lerp(endingCamera.transform.position, targetPos, dt * 4.5f);
                Quaternion targetRot = Quaternion.LookRotation((targetLook - endingCamera.transform.position).normalized, Vector3.up);
                endingCamera.transform.rotation = Quaternion.Slerp(endingCamera.transform.rotation, targetRot, dt * 4.5f);
            }
        }

        private void ApplyLonelySlumpLateUpdatePose()
        {
            if (lonelyPlayerAnimator == null || !lonelyPlayerAnimator.isHuman) return;

            // Lonely(Idle_HardDay) 클립 위에 축 처진 어깨·고개 숙임·깊은 한숨 호흡을 덧입혀 외로움을 분명하게 표현
            float sigh = Mathf.Sin(lonelyPoseElapsed * 1.15f);
            float headSway = Mathf.Sin(lonelyPoseElapsed * 0.45f);

            Transform spine = lonelyPlayerAnimator.GetBoneTransform(HumanBodyBones.Spine);
            Transform chest = lonelyPlayerAnimator.GetBoneTransform(HumanBodyBones.Chest);
            Transform neck = lonelyPlayerAnimator.GetBoneTransform(HumanBodyBones.Neck);
            Transform head = lonelyPlayerAnimator.GetBoneTransform(HumanBodyBones.Head);
            Transform lShoulder = lonelyPlayerAnimator.GetBoneTransform(HumanBodyBones.LeftShoulder);
            Transform rShoulder = lonelyPlayerAnimator.GetBoneTransform(HumanBodyBones.RightShoulder);
            Transform lUpperArm = lonelyPlayerAnimator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            Transform rUpperArm = lonelyPlayerAnimator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            Transform lLowerArm = lonelyPlayerAnimator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            Transform rLowerArm = lonelyPlayerAnimator.GetBoneTransform(HumanBodyBones.RightLowerArm);

            if (spine != null) spine.localRotation *= Quaternion.Euler(10f + sigh * 1.8f, 0f, 0f);
            if (chest != null) chest.localRotation *= Quaternion.Euler(11f + sigh * 2.2f, 0f, 0f);
            if (neck != null) neck.localRotation *= Quaternion.Euler(12f + sigh * 1.5f, -5f + headSway * 4f, 0f);
            if (head != null) head.localRotation *= Quaternion.Euler(18f + sigh * 2.0f, -8f + headSway * 5f, 4f * headSway);
            if (lShoulder != null) lShoulder.localRotation *= Quaternion.Euler(8f, 0f, -7f - sigh * 1.5f);
            if (rShoulder != null) rShoulder.localRotation *= Quaternion.Euler(8f, 0f,  7f + sigh * 1.5f);
            if (lUpperArm != null) lUpperArm.localRotation *= Quaternion.Euler(12f, 0f, -8f);
            if (rUpperArm != null) rUpperArm.localRotation *= Quaternion.Euler(12f, 0f,  8f);
            if (lLowerArm != null) lLowerArm.localRotation *= Quaternion.Euler(14f, 0f, 0f);
            if (rLowerArm != null) rLowerArm.localRotation *= Quaternion.Euler(14f, 0f, 0f);
        }

        private void BuildColdMetalChair(Transform parent, string objName, Vector3 localPos, float rotY, Material matIron, Material matDarkSteel)
        {
            Transform chair = MakeGroup(objName, parent).transform;
            chair.localPosition = localPos;
            chair.localEulerAngles = new Vector3(0f, rotY, 0f);

            // 차가운 철제 파이프 다리 4개 + 하단 보강 가로대
            float[] lx = { -0.23f, 0.23f };
            float[] lz = { -0.23f, 0.23f };
            for (int ix = 0; ix < lx.Length; ix++)
            {
                for (int iz = 0; iz < lz.Length; iz++)
                {
                    MakeCyl("MetalLeg", chair, new Vector3(lx[ix], 0.22f, lz[iz]), new Vector3(0.026f, 0.22f, 0.026f), matIron);
                    MakeCyl("RubberCap", chair, new Vector3(lx[ix], 0.014f, lz[iz]), new Vector3(0.034f, 0.014f, 0.034f), matDarkSteel);
                }
            }

            MakeBox("CrossBrace_L", chair, new Vector3(-0.23f, 0.15f, 0f), new Vector3(0.022f, 0.022f, 0.44f), matIron);
            MakeBox("CrossBrace_R", chair, new Vector3( 0.23f, 0.15f, 0f), new Vector3(0.022f, 0.022f, 0.44f), matIron);
            MakeBox("CrossBrace_B", chair, new Vector3(0f, 0.15f, -0.23f), new Vector3(0.44f, 0.022f, 0.022f), matIron);

            // 얇고 차가운 철판 좌석
            MakeBox("MetalSeatFrame", chair, new Vector3(0f, 0.44f, 0f), new Vector3(0.50f, 0.026f, 0.48f), matIron);
            MakeBox("MetalSeatPan", chair, new Vector3(0f, 0.456f, 0.01f), new Vector3(0.44f, 0.016f, 0.42f), matDarkSteel);

            // 등받이 철제 기둥 2개 + 수평 철판 2단
            MakeCyl("BackPost_L", chair, new Vector3(-0.22f, 0.72f, -0.22f), new Vector3(0.026f, 0.28f, 0.026f), matIron);
            MakeCyl("BackPost_R", chair, new Vector3( 0.22f, 0.72f, -0.22f), new Vector3(0.026f, 0.28f, 0.026f), matIron);
            MakeBox("BackSlat_Top", chair, new Vector3(0f, 0.92f, -0.22f), new Vector3(0.46f, 0.13f, 0.022f), matDarkSteel);
            MakeBox("BackSlat_Mid", chair, new Vector3(0f, 0.73f, -0.22f), new Vector3(0.44f, 0.07f, 0.020f), matIron);
        }

        private void BuildLonelySideTable(Transform parent, Vector3 localPos, Material matGold, Material matMarble)
        {
            Transform table = MakeGroup("LonelySideTable", parent).transform;
            table.localPosition = localPos;

            MakeCyl("TableBase", table, new Vector3(0f, 0.03f, 0f), new Vector3(0.46f, 0.03f, 0.46f), matGold);
            MakeCyl("TablePillar", table, new Vector3(0f, 0.33f, 0f), new Vector3(0.08f, 0.30f, 0.08f), matGold);
            MakeCyl("TableTop_Rim", table, new Vector3(0f, 0.64f, 0f), new Vector3(0.76f, 0.03f, 0.76f), matGold);
            MakeCyl("TableTop_Marble", table, new Vector3(0f, 0.655f, 0f), new Vector3(0.71f, 0.025f, 0.71f), matMarble);

            // 좌측(사장) 잔만 홀로 서 있고, 우측(알바) 잔은 옆으로 쓰러져 방치된 연출
            Transform cupLeft = MakeGroup("GoldenGoblet_PlayerAlone", table).transform;
            cupLeft.localPosition = new Vector3(-0.18f, 0.68f, 0.06f);
            MakeCyl("Foot", cupLeft, new Vector3(0f, 0.01f, 0f), new Vector3(0.07f, 0.01f, 0.07f), matGold);
            MakeCyl("Stem", cupLeft, new Vector3(0f, 0.06f, 0f), new Vector3(0.018f, 0.05f, 0.018f), matGold);
            MakeCyl("Bowl", cupLeft, new Vector3(0f, 0.14f, 0f), new Vector3(0.08f, 0.05f, 0.08f), matGold);

            Transform cupRight = MakeGroup("GoldenGoblet_KnockedOver", table).transform;
            cupRight.localPosition = new Vector3(0.16f, 0.70f, -0.02f);
            cupRight.localEulerAngles = new Vector3(84f, 38f, 0f);
            MakeCyl("Foot", cupRight, new Vector3(0f, 0.01f, 0f), new Vector3(0.07f, 0.01f, 0.07f), matGold);
            MakeCyl("Stem", cupRight, new Vector3(0f, 0.06f, 0f), new Vector3(0.018f, 0.05f, 0.018f), matGold);
            MakeCyl("Bowl", cupRight, new Vector3(0f, 0.14f, 0f), new Vector3(0.08f, 0.05f, 0.08f), matGold);
        }

        private void BuildBloodDyingMessageUnderChair(Transform roomRoot, float daisTopY, Shader urpLit)
        {
            Transform bloodGroup = MakeGroup("02B_BloodDyingMessage", roomRoot).transform;

            // 1. 철제 의자 아래~다잉메시지 주변의 불규칙하고 거친 혈흔 웅덩이·끌림 자국 (동그란 원판 제거)
            Texture2D jaggedSmearTex = CreateProceduralJaggedBloodSmearTexture(seed: 17);
            Texture2D jaggedPoolTex = CreateProceduralJaggedBloodSmearTexture(seed: 53);
            Material matBloodUnder = CreateUnlitBloodSmearMaterial(jaggedPoolTex, new Color(0.72f, 0.72f, 0.72f, 0.94f));
            Material matBloodTrail = CreateUnlitBloodSmearMaterial(jaggedSmearTex, new Color(0.66f, 0.66f, 0.66f, 0.88f));

            CreateBloodDecalQuad(bloodGroup, "ChairBloodPool_Under", new Vector3(1.24f, daisTopY + 0.014f, 1.84f), 26f, new Vector2(1.48f, 1.12f), matBloodUnder);
            CreateBloodDecalQuad(bloodGroup, "ChairBloodSmear_Mid", new Vector3(1.04f, daisTopY + 0.015f, 1.38f), -34f, new Vector2(1.62f, 0.96f), matBloodTrail);
            CreateBloodDecalQuad(bloodGroup, "ChairBloodSmear_Edge", new Vector3(1.18f, daisTopY + 0.016f, 0.94f), 148f, new Vector2(1.36f, 0.72f), matBloodTrail);

            // URP_DirtyWaterSpill 셰이더가 있으면 _SpreadProgress = 1.0f로 불규칙한 스플래터 레이어도 중첩
            Material baseSpillMat = Resources.Load<Material>("Spills/Mat_DirtyWaterSpill");
            Shader spillShader = (baseSpillMat != null ? baseSpillMat.shader : null)
                ?? Resources.Load<Shader>("Spills/URP_DirtyWaterSpill")
                ?? Shader.Find("ConvenienceStore/URP_DirtyWaterSpill");
            Texture2D spillAtlas = (baseSpillMat != null && baseSpillMat.HasProperty("_SplatterAtlas")
                ? baseSpillMat.GetTexture("_SplatterAtlas") as Texture2D
                : null)
                ?? Resources.Load<Texture2D>("Spills/Tex_FloorSpillSplatterAtlas");
            if (spillShader != null && spillAtlas != null)
            {
                Material spillOverlay = CreateSpillBloodMaterial(spillShader, spillAtlas, variantIndex: 2f, mirrorFlip: -1f, seed: 8.31f);
                spillOverlay.SetFloat("_SpreadProgress", 1.0f);
                CreateBloodDecalQuad(bloodGroup, "ChairBloodAtlas_Splatter", new Vector3(1.18f, daisTopY + 0.017f, 1.56f), -19f, new Vector2(1.44f, 1.18f), spillOverlay);
            }

            // 2. 철제 의자 밑 바닥에 피로 휘갈겨 적은 다잉메시지 ("너혼자 잘먹고 잘살아라")
            GameObject canvasObj = new GameObject("DyingMessageFloorCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            canvasObj.transform.SetParent(bloodGroup, false);
            canvasObj.transform.localPosition = new Vector3(1.06f, daisTopY + 0.022f, 1.12f);
            // X +90도 회전: 바닥에 평평하게 눕고, 앞쪽 카메라(-Z→+Z)에서 좌→우 정방향으로 읽힘
            canvasObj.transform.localRotation = Quaternion.Euler(90f, -7f, 0f);
            canvasObj.transform.localScale = Vector3.one * 0.00235f;

            Canvas worldCanvas = canvasObj.GetComponent<Canvas>();
            worldCanvas.renderMode = RenderMode.WorldSpace;
            worldCanvas.sortingOrder = 10;

            RectTransform canvasRt = canvasObj.GetComponent<RectTransform>();
            canvasRt.sizeDelta = new Vector2(720f, 340f);

            Font handFont = ResolveHandwritingFont();

            // 뒤쪽 번짐(어두운 핏자국 그림자 레이어)
            Text smearText = CreateUiLabel(
                "BloodMessageSmear",
                canvasObj.transform,
                handFont,
                "너혼자\n잘먹고 잘살아라",
                76,
                new Color(0.20f, 0.006f, 0.006f, 0.90f),
                TextAnchor.MiddleCenter);
            smearText.lineSpacing = 1.08f;
            StretchRect(smearText.rectTransform, 6f, -6f, 6f, -6f);

            // 앞쪽 검붉은 핏자국 글씨 레이어
            Text mainText = CreateUiLabel(
                "BloodMessageMain",
                canvasObj.transform,
                handFont,
                "너혼자\n잘먹고 잘살아라",
                76,
                new Color(0.54f, 0.018f, 0.018f, 0.98f),
                TextAnchor.MiddleCenter);
            mainText.lineSpacing = 1.08f;
            StretchRect(mainText.rectTransform, 0f, 0f, 0f, 0f);

            Outline bloodOutline = mainText.gameObject.AddComponent<Outline>();
            bloodOutline.effectColor = new Color(0.14f, 0.004f, 0.004f, 0.92f);
            bloodOutline.effectDistance = new Vector2(2.5f, -2.5f);
        }

        private Material CreateUnlitBloodSmearMaterial(Texture2D bloodTex, Color tint)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
            Material mat = new Material(shader) { name = "Runtime_JaggedBloodSmear" };
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", bloodTex);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", bloodTex);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", tint);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", tint);
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 0f);
            if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)RenderQueue.Transparent;
            createdRuntimeAssets.Add(mat);
            return mat;
        }

        private Texture2D CreateProceduralJaggedBloodSmearTexture(int seed)
        {
            const int sz = 256;
            Texture2D tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            Color[] pixels = new Color[sz * sz];
            System.Random rng = new System.Random(seed);

            // 비대칭 혈흔 덩어리(4개) + 손가락/끌림 줄기(9개) + 거친 튄 핏방울(26개)
            int blobCount = 4;
            Vector2[] blobPos = new Vector2[blobCount];
            Vector2[] blobRad = new Vector2[blobCount];
            float[] blobAng = new float[blobCount];
            for (int i = 0; i < blobCount; i++)
            {
                blobPos[i] = new Vector2((float)(rng.NextDouble() * 0.62 - 0.31), (float)(rng.NextDouble() * 0.56 - 0.28));
                blobRad[i] = new Vector2((float)(0.16 + rng.NextDouble() * 0.22), (float)(0.09 + rng.NextDouble() * 0.16));
                blobAng[i] = (float)(rng.NextDouble() * Mathf.PI * 2f);
            }

            int streakCount = 9;
            Vector2[] sA = new Vector2[streakCount];
            Vector2[] sB = new Vector2[streakCount];
            float[] sW = new float[streakCount];
            for (int i = 0; i < streakCount; i++)
            {
                Vector2 start = new Vector2((float)(rng.NextDouble() * 0.70 - 0.35), (float)(rng.NextDouble() * 0.64 - 0.32));
                float dirAng = (float)(rng.NextDouble() * Mathf.PI * 2f);
                float len = (float)(0.24 + rng.NextDouble() * 0.44);
                sA[i] = start;
                sB[i] = start + new Vector2(Mathf.Cos(dirAng), Mathf.Sin(dirAng)) * len;
                sW[i] = (float)(0.012 + rng.NextDouble() * 0.030);
            }

            int speckCount = 26;
            Vector2[] spPos = new Vector2[speckCount];
            Vector2[] spDir = new Vector2[speckCount];
            float[] spLen = new float[speckCount];
            float[] spW = new float[speckCount];
            for (int i = 0; i < speckCount; i++)
            {
                float a = (float)(rng.NextDouble() * Mathf.PI * 2f);
                float r = (float)(0.20 + rng.NextDouble() * 0.62);
                spPos[i] = new Vector2(Mathf.Cos(a) * r, Mathf.Sin(a) * r);
                spDir[i] = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                spLen[i] = (float)(0.015 + rng.NextDouble() * 0.065);
                spW[i] = (float)(0.008 + rng.NextDouble() * 0.022);
            }

            Color deepBlood = new Color(0.18f, 0.005f, 0.007f, 1f);
            Color darkCrimson = new Color(0.42f, 0.014f, 0.018f, 1f);
            float seedOff = seed * 0.137f;

            for (int y = 0; y < sz; y++)
            {
                float ny = (y / (float)(sz - 1)) * 2f - 1f;
                for (int x = 0; x < sz; x++)
                {
                    float nx = (x / (float)(sz - 1)) * 2f - 1f;
                    Vector2 p = new Vector2(nx, ny);

                    float n1 = Mathf.PerlinNoise(nx * 4.2f + 11.3f + seedOff, ny * 4.2f + 7.1f);
                    float n2 = Mathf.PerlinNoise(nx * 11.5f + 3.7f, ny * 11.5f + 19.4f + seedOff);
                    float warp = (n1 - 0.5f) * 0.22f + (n2 - 0.5f) * 0.09f;

                    float density = 0f;

                    for (int i = 0; i < blobCount; i++)
                    {
                        Vector2 d = p - blobPos[i];
                        float ca = Mathf.Cos(blobAng[i]);
                        float sa = Mathf.Sin(blobAng[i]);
                        float rx = (d.x * ca - d.y * sa) / blobRad[i].x;
                        float ry = (d.x * sa + d.y * ca) / blobRad[i].y;
                        float ang = Mathf.Atan2(ry, rx);
                        float jagged = 0.24f * Mathf.Sin(ang * 3f + i * 1.9f) +
                                       0.16f * Mathf.Cos(ang * 5f - i * 2.3f) +
                                       0.10f * Mathf.Sin(ang * 9f + seedOff);
                        float dist = Mathf.Sqrt(rx * rx + ry * ry) + warp * 1.6f - jagged;
                        float v = 1f - Mathf.SmoothStep(0.72f, 1.04f, dist);
                        if (v > density) density = v;
                    }

                    for (int i = 0; i < streakCount; i++)
                    {
                        Vector2 ab = sB[i] - sA[i];
                        float abLenSq = Mathf.Max(0.0001f, ab.sqrMagnitude);
                        float t = Mathf.Clamp01(Vector2.Dot(p - sA[i], ab) / abLenSq);
                        Vector2 proj = sA[i] + ab * t;
                        float dist = Vector2.Distance(p, proj) + Mathf.Abs(warp) * 0.12f;
                        float w = sW[i] * Mathf.Lerp(1.25f, 0.28f, t);
                        float v = (1f - Mathf.SmoothStep(w * 0.55f, w * 1.25f, dist)) * Mathf.Lerp(0.92f, 0.52f, t);
                        if (v > density) density = v;
                    }

                    for (int i = 0; i < speckCount; i++)
                    {
                        Vector2 d = p - spPos[i];
                        float along = Vector2.Dot(d, spDir[i]);
                        float perp = Mathf.Abs(d.x * -spDir[i].y + d.y * spDir[i].x);
                        float norm = Mathf.Sqrt((along * along) / (spLen[i] * spLen[i]) + (perp * perp) / (spW[i] * spW[i]));
                        float v = (1f - Mathf.SmoothStep(0.65f, 1.05f, norm + warp * 0.9f)) * 0.88f;
                        if (v > density) density = v;
                    }

                    // 가장자리 부드럽게 컷오프
                    float edgeFade = 1f - Mathf.SmoothStep(0.84f, 0.99f, Mathf.Max(Mathf.Abs(nx), Mathf.Abs(ny)));
                    float alpha = Mathf.Clamp01(density * edgeFade);
                    Color col = Color.Lerp(darkCrimson, deepBlood, Mathf.Clamp01(alpha * 0.85f + n2 * 0.25f));
                    col.a = alpha;
                    pixels[y * sz + x] = col;
                }
            }

            tex.SetPixels(pixels);
            tex.Apply(false, false);
            createdRuntimeAssets.Add(tex);
            return tex;
        }

        private void CreateBloodDecalQuad(Transform parent, string name, Vector3 localPos, float yawDeg, Vector2 size, Material mat)
        {
            GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
            q.name = name;
            q.transform.SetParent(parent, false);
            q.transform.localPosition = localPos;
            q.transform.localRotation = Quaternion.Euler(90f, yawDeg, 0f);
            q.transform.localScale = new Vector3(size.x, size.y, 1f);
            Collider col = q.GetComponent<Collider>();
            if (col != null) Destroy(col);
            Renderer r = q.GetComponent<Renderer>();
            if (r != null)
            {
                r.sharedMaterial = mat;
                r.shadowCastingMode = ShadowCastingMode.Off;
            }
        }

        private Font ResolveHandwritingFont()
        {
            Font[] loadedFonts = Resources.FindObjectsOfTypeAll<Font>();
            for (int i = 0; i < loadedFonts.Length; i++)
            {
                Font f = loadedFonts[i];
                if (f != null && f.name.IndexOf("Kyobo", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return f;
                }
            }

            return ResolveUiFont();
        }

        // =========================================================================
        // 2. 매출 실패 엔딩: 매장 내부 양복 조직원 처형 (BadEnding1_TargetShortfall)
        // =========================================================================

        private void BuildTargetShortfallStage()
        {
            // 매출 실패 엔딩에서는 긴장된 정적과 출입문 벨·총성이 돋보이도록 BGM을 확실히 끈다.
            FindAnyObjectByType<StoreAudioManager>()?.StopBgm();

            StoreLayoutInfo layout = ResolveStoreLayout();
            shortfallIndoorFloorY = ResolveIndoorFloorSurfaceY(new Vector3(-2.8f, 0f, -1.4f), layout);
            shortfallCeilingY = ResolveStoreCeilingBottomY(shortfallIndoorFloorY);
            shortfallOverheadHeight = Mathf.Clamp(shortfallCeilingY - shortfallIndoorFloorY - 0.36f, 2.25f, 2.68f);

            // 늦은 밤 한적하고 선명하게 잘 보이는 편의점 내부 느와르 조명
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.18f, 0.21f, 0.28f);
            RenderSettings.ambientEquatorColor = new Color(0.20f, 0.22f, 0.26f);
            RenderSettings.ambientGroundColor = new Color(0.10f, 0.11f, 0.14f);
            RenderSettings.ambientIntensity = 0.92f;
            RenderSettings.fog = false;

            endingCamera.clearFlags = CameraClearFlags.SolidColor;
            endingCamera.backgroundColor = new Color(0.03f, 0.04f, 0.07f, 1f);
            SetSceneDirectionalLights(new Vector3(32f, -145f, 0f), new Color(0.46f, 0.56f, 0.76f), 0.26f, LightShadows.Soft);
            DimStoreIndoorLights(0.58f);
            EnsureExteriorVisible();

            Shader urpLit = ResolveUrpLitShader();
            Material matGunMetal = CreateRuntimeMat(urpLit, new Color(0.10f, 0.11f, 0.13f, 1f), 0.75f, 0.52f);
            Material matMuzzleFlash = CreateRuntimeMat(urpLit, new Color(1.00f, 0.86f, 0.36f, 1f), 0f, 0.2f, new Color(1.00f, 0.62f, 0.12f) * 6.5f);

            // 1. 실제 편의점 출입문(Door_Threshold) 및 안쪽/바깥쪽 경로 앵커 계산
            GameObject mapRoot = GameObject.Find("ConvenienceStore_Map");
            Vector3 doorPos = new Vector3(layout.DoorX, shortfallIndoorFloorY, layout.FrontZ - 0.55f);
            if (mapRoot != null)
            {
                Transform doorTr = mapRoot.transform.Find("Storefront/Door_Threshold");
                if (doorTr != null)
                {
                    doorPos = new Vector3(doorTr.position.x, shortfallIndoorFloorY, doorTr.position.z);
                }
            }
            shortfallDoorPos = doorPos;

            Vector3 outward = (doorPos.z - layout.FloorBounds.center.z) >= 0f ? Vector3.forward : Vector3.back;
            Vector3 doorInside = SampleShortfallNavMesh(doorPos - outward * 1.35f, shortfallIndoorFloorY);
            Vector3 doorOutside = doorPos + outward * 2.45f;
            doorOutside.y = shortfallIndoorFloorY;

            // 2. 검증된 넓고 트인 중앙 통로(결제 대기열 라인 z=-1.55 근방)에 사장님 배치
            //    매대/진열장 가림 없이 계산대 앞~중앙 통로와 다가오는 조직원 3명이 한눈에 잘 보이도록 배치
            Vector3 bossDesired = new Vector3(-3.00f, shortfallIndoorFloorY, -1.18f);
            shortfallBossWorkPos = SampleShortfallNavMesh(bossDesired, shortfallIndoorFloorY);
            shortfallIndoorFloorY = ResolveIndoorFloorSurfaceY(shortfallBossWorkPos, layout);
            shortfallBossWorkPos.y = shortfallIndoorFloorY;

            // 초반에는 북쪽 매대(Snack_Shelf) 쪽을 보며 정리 동작 수행
            shortfallBossWorkLookPos = shortfallBossWorkPos + new Vector3(0.05f, 1.15f, 0.95f);
            if (mapRoot != null)
            {
                Transform targetShelf = mapRoot.transform.Find("Snack_Shelf") ?? mapRoot.transform.Find("Ramen_Shelf");
                if (targetShelf != null)
                {
                    Bounds sb = CalculateWorldBounds(targetShelf.gameObject);
                    shortfallBossWorkLookPos = new Vector3(
                        Mathf.Clamp(shortfallBossWorkPos.x, sb.min.x, sb.max.x),
                        shortfallIndoorFloorY + 1.15f,
                        sb.min.z + 0.12f);
                }
            }

            Vector3 toShelf = shortfallBossWorkLookPos - shortfallBossWorkPos;
            toShelf.y = 0f;
            shortfallBossWorkRot = toShelf.sqrMagnitude > 0.001f
                ? Quaternion.LookRotation(toShelf.normalized, Vector3.up)
                : Quaternion.identity;

            // 3. 같은 트인 중앙 통로 동쪽(+X)에 양복 조직원 3명 정지 대형 배치 (카메라 시야에서 서로 겹치지 않게 좌우 전개)
            Vector3 leaderStop = SampleShortfallNavMesh(new Vector3(-0.55f, shortfallIndoorFloorY, -1.58f), shortfallIndoorFloorY);
            Vector3 leftStop = SampleShortfallNavMesh(new Vector3(0.20f, shortfallIndoorFloorY, -0.95f), shortfallIndoorFloorY);
            Vector3 rightStop = SampleShortfallNavMesh(new Vector3(0.15f, shortfallIndoorFloorY, -2.05f), shortfallIndoorFloorY);

            Vector3 bossToLeader = leaderStop - shortfallBossWorkPos;
            bossToLeader.y = 0f;
            shortfallBossFallForwardDir = bossToLeader.sqrMagnitude > 0.001f ? bossToLeader.normalized : Vector3.right;
            shortfallBossFaceEnforcersRot = Quaternion.LookRotation(shortfallBossFallForwardDir, Vector3.up);

            shortfallFallenBodyCenter = shortfallBossWorkPos + shortfallBossFallForwardDir * 0.72f;
            shortfallFallenBodyCenter.y = shortfallIndoorFloorY;
            shortfallFallenTorsoCenter = shortfallFallenBodyCenter;

            // 부드러운 실내 천장 조명 (시체와 번지는 피를 또렷이 비추되 과도한 흰 반사광 방지)
            shortfallOverheadBodyLight = CreateWorldPointLight(
                stageRoot.transform,
                "NoirIndoorLight_OverheadBody",
                new Vector3(shortfallFallenBodyCenter.x, shortfallCeilingY - 0.25f, shortfallFallenBodyCenter.z),
                new Color(0.92f, 0.92f, 0.96f),
                9.5f,
                2.5f);
            CreateWorldPointLight(
                stageRoot.transform,
                "NoirIndoorLight_DoorCorridor",
                new Vector3(doorInside.x, shortfallCeilingY - 0.25f, doorInside.z),
                new Color(0.70f, 0.80f, 0.98f),
                11.0f,
                2.4f);

            // 4. 사장님 캐릭터 스폰 및 발바닥 지면 정확 접지
            SpawnShortfallBossCharacter(
                stageRoot.transform,
                shortfallBossWorkPos,
                shortfallBossWorkRot,
                urpLit,
                out shortfallBossRoot,
                out shortfallBossAnim,
                out shortfallBossAnimator);
            shortfallBossVisualRoot = ResolveActorVisualRoot(shortfallBossRoot, shortfallBossAnimator);
            shortfallBossStandingVisualY = GroundStandingCharacterToFloor(
                shortfallBossRoot,
                shortfallBossVisualRoot,
                shortfallBossAnimator,
                shortfallIndoorFloorY);

            // 5. 바깥에서 출입문으로 천천히 걸어 들어와 쏘고 다시 문으로 나가는 양복 조직원 3명
            (string objName, string[] prefabs, Vector3 stopPos, float enterDelay, float exitDelay, float lateralExit)[] specs =
            {
                ("Enforcer_Leader", new[] { "man_business", "man_butler", "woman_business" }, leaderStop, 0.00f, 0.00f,  0.00f),
                ("Enforcer_Left",   new[] { "man_butler", "man_business", "woman_business" }, leftStop,   0.55f, 0.45f, -1.25f),
                ("Enforcer_Right",  new[] { "woman_business", "man_business", "man_butler" }, rightStop,  1.05f, 0.85f,  1.25f)
            };

            shortfallEnforcers = new ShortfallEnforcerActor[specs.Length];
            for (int i = 0; i < specs.Length; i++)
            {
                Vector3 enterStart = doorOutside + outward * (i * 0.82f) + new Vector3((i - 1) * 0.28f, 0f, 0f);
                enterStart.y = shortfallIndoorFloorY;
                Vector3 exitEnd = doorOutside + outward * (1.75f + i * 0.55f) + new Vector3(specs[i].lateralExit, 0f, 0f);
                exitEnd.y = shortfallIndoorFloorY;

                Vector3[] enterPath = BuildIndoorDoorEnterPath(enterStart, doorPos, doorInside, specs[i].stopPos, shortfallIndoorFloorY);
                Vector3[] exitPath = BuildIndoorDoorExitPath(specs[i].stopPos, doorInside, doorPos, exitEnd, shortfallIndoorFloorY);

                Vector3 initialForward = enterPath.Length >= 2 ? (enterPath[1] - enterPath[0]) : -outward;
                initialForward.y = 0f;
                Quaternion startRot = initialForward.sqrMagnitude > 0.001f
                    ? Quaternion.LookRotation(initialForward.normalized, Vector3.up)
                    : Quaternion.LookRotation(-outward, Vector3.up);

                SpawnSuitedEnforcerCharacter(
                    stageRoot.transform,
                    specs[i].objName,
                    enterPath[0],
                    startRot,
                    specs[i].prefabs,
                    true,
                    matGunMetal,
                    matMuzzleFlash,
                    urpLit,
                    out Transform actorRoot,
                    out NpcCharacterAnimation anim,
                    out Animator enforcerAnimator,
                    out Animator gunAnimator,
                    out GameObject muzzleObj,
                    out Light muzzleLight);

                Transform enforcerVisual = ResolveActorVisualRoot(actorRoot, enforcerAnimator);
                GroundStandingCharacterToFloor(actorRoot, enforcerVisual, enforcerAnimator, shortfallIndoorFloorY);

                shortfallEnforcers[i] = new ShortfallEnforcerActor
                {
                    Root = actorRoot,
                    Anim = anim,
                    Animator = enforcerAnimator,
                    GunAnimator = gunAnimator,
                    EnterWaypoints = enterPath,
                    ExitWaypoints = exitPath,
                    EnterDelay = specs[i].enterDelay,
                    ExitDelay = specs[i].exitDelay,
                    MuzzleFlashObj = muzzleObj,
                    MuzzleFlashLight = muzzleLight
                };
            }

            // 6. 바닥에 서서히 번져나가는 선명한 검붉은 핏자국 데칼 (URP_DirtyWaterSpill SDF 셰이더 활용)
            BuildShortfallBloodPoolVisuals(stageRoot.transform, shortfallFallenBodyCenter);

            // 7. 총성 오디오 준비 (실제 9mm 권총 SFX 우선, 누락 시 프로시저럴 폴백)
            shortfallAudioSource = stageRoot.AddComponent<AudioSource>();
            shortfallAudioSource.spatialBlend = 0f;
            shortfallAudioSource.playOnAwake = false;
            shortfallAudioSource.ignoreListenerPause = true;
            shortfallGunshotClip = Resources.Load<AudioClip>(PistolShotAudioResourcePath);
            if (shortfallGunshotClip == null)
            {
                shortfallGunshotClip = CreateProceduralGunshotClip();
            }

            // 8. 군더더기 무빙 없이 한눈에 또렷하게 잘 보이는 고정 카메라 프리셋 (검증된 계산대 앞 통로 x=-5.45, z=-1.80)
            sMainStaticLook = new Vector3(-1.75f, shortfallIndoorFloorY + 0.96f, -1.42f);
            sMainStaticCamPos = ResolveClearIndoorCameraPosition(
                new Vector3(-5.45f, shortfallIndoorFloorY + 1.66f, -1.80f),
                sMainStaticLook,
                layout.FloorBounds,
                shortfallCeilingY);

            sCloseStandoffLook = Vector3.Lerp(shortfallBossWorkPos, leaderStop, 0.45f) + Vector3.up * 1.05f;
            sCloseStandoffCamPos = ResolveClearIndoorCameraPosition(
                new Vector3(-4.15f, shortfallIndoorFloorY + 1.52f, -1.95f),
                sCloseStandoffLook,
                layout.FloorBounds,
                shortfallCeilingY);

            RefreshShortfallOverheadCameraPreset();

            endingCamera.fieldOfView = 55f;
            RestartShortfallSequence();
        }

        public void RestartShortfallSequence()
        {
            if (shortfallSequenceCoroutine != null)
            {
                StopCoroutine(shortfallSequenceCoroutine);
                shortfallSequenceCoroutine = null;
            }
            if (shortfallAudioSource != null)
            {
                shortfallAudioSource.Stop();
            }
            ResetEndingBgmForReplay(deferUntilBombDetonation: false);

            ClearSpawnedTransientEffects();
            cinematicElapsed = 0f;
            shortfallPhase = 0;
            shortfallPhaseElapsed = 0f;
            shortfallImpactFlashAlpha = 0f;
            shortfallMuzzleFlashRemaining = 0f;
            shortfallShakeTime = 0f;
            shortfallBloodSpreading = false;
            shortfallBloodElapsed = 0f;
            shortfallDoorEnterChimePlayed = false;
            shortfallDoorExitChimePlayed = false;
            shortfallOverheadCutApplied = false;
            shortfallOverheadElapsed = 0f;

            shortfallFallenBodyCenter = shortfallBossWorkPos + shortfallBossFallForwardDir * 0.72f;
            shortfallFallenBodyCenter.y = shortfallIndoorFloorY;
            shortfallFallenTorsoCenter = shortfallFallenBodyCenter;
            ResetShortfallBloodPoolVisuals();
            RefreshShortfallOverheadCameraPreset();

            if (shortfallImpactFlashImg != null)
            {
                shortfallImpactFlashImg.color = new Color(0.75f, 0.04f, 0.04f, 0f);
            }

            if (shortfallBossRoot != null)
            {
                shortfallBossRoot.SetPositionAndRotation(shortfallBossWorkPos, shortfallBossWorkRot);
            }
            if (shortfallBossVisualRoot != null)
            {
                shortfallBossVisualRoot.localPosition = new Vector3(0f, shortfallBossStandingVisualY, 0f);
            }
            if (shortfallBossAnimator != null)
            {
                shortfallBossAnimator.speed = 1f;
            }
            if (shortfallBossAnim != null && shortfallBossAnim.CanShow(NpcAnimationState.Stock))
            {
                shortfallBossAnim.Show(NpcAnimationState.Stock, shortfallBossWorkLookPos, 0.25f);
            }
            else
            {
                ShowPreferredAnimation(shortfallBossAnim, NpcAnimationState.Wait, NpcAnimationState.Idle);
            }

            for (int i = 0; i < shortfallEnforcers.Length; i++)
            {
                ShortfallEnforcerActor enforcer = shortfallEnforcers[i];
                if (enforcer.Root != null && enforcer.EnterWaypoints != null && enforcer.EnterWaypoints.Length > 0)
                {
                    enforcer.Root.gameObject.SetActive(true);
                    Vector3 dir = enforcer.EnterWaypoints.Length >= 2
                        ? (enforcer.EnterWaypoints[1] - enforcer.EnterWaypoints[0])
                        : Vector3.back;
                    dir.y = 0f;
                    Quaternion initRot = dir.sqrMagnitude > 0.001f
                        ? Quaternion.LookRotation(dir.normalized, Vector3.up)
                        : Quaternion.identity;
                    enforcer.Root.SetPositionAndRotation(enforcer.EnterWaypoints[0], initRot);
                }
                if (enforcer.MuzzleFlashObj != null) enforcer.MuzzleFlashObj.SetActive(false);
                if (enforcer.MuzzleFlashLight != null) enforcer.MuzzleFlashLight.intensity = 0f;
                if (enforcer.Animator != null) enforcer.Animator.speed = 1f;
                ShowPreferredAnimation(enforcer.Anim, NpcAnimationState.Idle, NpcAnimationState.Wait);
            }

            if (manualShotIndex == 0 && endingCamera != null)
            {
                endingCamera.fieldOfView = 55f;
                endingCamera.transform.position = sMainStaticCamPos;
                endingCamera.transform.LookAt(sMainStaticLook);
            }

            shortfallSequenceCoroutine = StartCoroutine(ShortfallSequenceRoutine());
        }

        private IEnumerator ShortfallSequenceRoutine()
        {
            // Phase 0: 페이드 인 동안 매장 안에서 매대를 정리하는 사장님
            shortfallPhase = 0;
            shortfallPhaseElapsed = 0f;
            while (cinematicRevealLeadRemaining > 0f)
            {
                shortfallPhaseElapsed += Time.unscaledDeltaTime;
                DriveBossShelfStockingPose(shortfallPhaseElapsed);
                yield return null;
            }

            // Phase 1: 양복 조직원 3명이 편의점 출입문으로 묵직하고 천천히 걸어들어와 통로를 따라 접근
            shortfallPhase = 1;
            shortfallPhaseElapsed = 0f;
            const float walkInDuration = 6.80f;
            const float noticeDelay = 3.10f;

            for (int i = 0; i < shortfallEnforcers.Length; i++)
            {
                if (shortfallEnforcers[i].Animator != null) shortfallEnforcers[i].Animator.speed = 0.80f;
                ShowPreferredAnimation(shortfallEnforcers[i].Anim, NpcAnimationState.Walk, NpcAnimationState.Idle);
            }

            while (shortfallPhaseElapsed < walkInDuration)
            {
                float dt = Time.unscaledDeltaTime;
                shortfallPhaseElapsed += dt;

                // 사장님: 처음에는 매대 정리(Stock), 문 벨소리와 발소리를 듣고 놀라며 조직원 쪽으로 돌아봄
                if (shortfallPhaseElapsed < noticeDelay)
                {
                    DriveBossShelfStockingPose(shortfallPhaseElapsed + 0.6f);
                }
                else
                {
                    if (shortfallBossRoot != null)
                    {
                        shortfallBossRoot.rotation = Quaternion.Slerp(
                            shortfallBossRoot.rotation,
                            shortfallBossFaceEnforcersRot,
                            dt * 6.5f);
                    }
                    ShowPreferredAnimation(shortfallBossAnim, NpcAnimationState.Wait, NpcAnimationState.Idle);
                }

                for (int i = 0; i < shortfallEnforcers.Length; i++)
                {
                    ShortfallEnforcerActor enforcer = shortfallEnforcers[i];
                    if (enforcer.Root == null || enforcer.EnterWaypoints == null || enforcer.EnterWaypoints.Length == 0) continue;

                    float actorDuration = Mathf.Max(0.8f, walkInDuration - enforcer.EnterDelay);
                    float rawT = Mathf.Clamp01((shortfallPhaseElapsed - enforcer.EnterDelay) / actorDuration);
                    float smoothT = rawT * rawT * (3f - 2f * rawT);

                    Vector3 pos = EvaluatePolyline(enforcer.EnterWaypoints, smoothT, out Vector3 tangent);
                    enforcer.Root.position = pos;

                    Vector3 faceDir = rawT > 0.88f
                        ? (shortfallBossWorkPos - pos)
                        : tangent;
                    faceDir.y = 0f;
                    if (faceDir.sqrMagnitude > 0.001f)
                    {
                        Quaternion targetRot = Quaternion.LookRotation(faceDir.normalized, Vector3.up);
                        enforcer.Root.rotation = Quaternion.Slerp(enforcer.Root.rotation, targetRot, dt * 8.5f);
                    }

                    // 선두 조직원이 출입문 문지방을 통과할 때 편의점 출입 벨소리 재생
                    if (i == 0 && !shortfallDoorEnterChimePlayed &&
                        Vector3.Distance(new Vector3(pos.x, 0f, pos.z), new Vector3(shortfallDoorPos.x, 0f, shortfallDoorPos.z)) < 1.15f)
                    {
                        shortfallDoorEnterChimePlayed = true;
                        PlayShortfallDoorChime(0.95f);
                    }
                }

                yield return null;
            }

            // 정지 위치 및 사장님 정면 방향 확정
            for (int i = 0; i < shortfallEnforcers.Length; i++)
            {
                ShortfallEnforcerActor enforcer = shortfallEnforcers[i];
                if (enforcer.Animator != null) enforcer.Animator.speed = 1f;
                if (enforcer.Root == null || enforcer.EnterWaypoints == null || enforcer.EnterWaypoints.Length == 0) continue;
                Vector3 endPos = enforcer.EnterWaypoints[enforcer.EnterWaypoints.Length - 1];
                enforcer.Root.position = endPos;
                Vector3 toBoss = shortfallBossWorkPos - endPos;
                toBoss.y = 0f;
                if (toBoss.sqrMagnitude > 0.001f)
                {
                    enforcer.Root.rotation = Quaternion.LookRotation(toBoss.normalized, Vector3.up);
                }
            }

            // Phase 2: 양복 조직원 3명 권총 겨누기 + 사장님 두 손 들고 항복
            shortfallPhase = 2;
            shortfallPhaseElapsed = 0f;
            const float aimDuration = 1.25f;

            while (shortfallPhaseElapsed < aimDuration)
            {
                float dt = Time.unscaledDeltaTime;
                shortfallPhaseElapsed += dt;
                float p = Mathf.Clamp01(shortfallPhaseElapsed / aimDuration);

                if (shortfallBossRoot != null)
                {
                    shortfallBossRoot.rotation = Quaternion.Slerp(
                        shortfallBossRoot.rotation,
                        shortfallBossFaceEnforcersRot,
                        dt * 9.0f);
                }
                if (shortfallBossAnim != null)
                {
                    if (shortfallBossAnim.CanShow(NpcAnimationState.Surrender))
                    {
                        shortfallBossAnim.Show(NpcAnimationState.Surrender, progress: p);
                    }
                    else
                    {
                        ShowPreferredAnimation(shortfallBossAnim, NpcAnimationState.Wait, NpcAnimationState.Idle);
                    }
                }

                Vector3 bossChest = (shortfallBossRoot != null ? shortfallBossRoot.position : shortfallBossWorkPos) + Vector3.up * 1.22f;
                for (int i = 0; i < shortfallEnforcers.Length; i++)
                {
                    NpcCharacterAnimation anim = shortfallEnforcers[i].Anim;
                    if (anim != null && anim.CanShow(NpcAnimationState.Point))
                    {
                        anim.Show(NpcAnimationState.Point, bossChest, p);
                    }
                    else
                    {
                        ShowPreferredAnimation(anim, NpcAnimationState.Idle, NpcAnimationState.Wait);
                    }
                }

                yield return null;
            }

            // Phase 3: 총성 발사!! (섬광 + 굉음 + 붉은 피격 플래시 + 사장님 쓰러짐 + 피 번짐 시작)
            shortfallPhase = 3;
            shortfallPhaseElapsed = 0f;

            if (shortfallAudioSource != null && shortfallGunshotClip != null)
            {
                shortfallAudioSource.PlayOneShot(shortfallGunshotClip, 0.96f * GetEffectiveEndingSfxVolume());
            }

            shortfallMuzzleFlashRemaining = 0.15f;
            shortfallImpactFlashAlpha = 0.44f;
            shortfallShakeTime = 0.40f;
            shortfallShakeMagnitude = 0.22f;

            if (shortfallEnforcers.Length > 0)
            {
                if (shortfallEnforcers[0].GunAnimator != null) shortfallEnforcers[0].GunAnimator.SetTrigger("Fire");
                if (shortfallEnforcers[0].MuzzleFlashObj != null) shortfallEnforcers[0].MuzzleFlashObj.SetActive(true);
                if (shortfallEnforcers[0].MuzzleFlashLight != null) shortfallEnforcers[0].MuzzleFlashLight.intensity = 28f;
            }

            // 사장님 피격 쓰러짐 모션 재생 (Death_FallForwards, loopTime=0)
            if (shortfallBossAnim != null)
            {
                ShowPreferredAnimation(shortfallBossAnim, NpcAnimationState.FallReaction, NpcAnimationState.Idle);
            }

            // Death_FallForwards 클립 전체 길이(88프레임 ≈ 2.93초) 동안 완전히 바닥에 쓰러질 때까지 유지
            const float aftermathHold = 3.15f;
            while (shortfallPhaseElapsed < aftermathHold)
            {
                shortfallPhaseElapsed += Time.unscaledDeltaTime;

                // 실제로 가슴/상체가 바닥에 닿아 완전히 쓰러진 뒤 한 박자 뒤부터 상체 아래로 피가 천천히 배어 나오기 시작
                bool bodyOnFloor = IsShortfallBossOnFloor();
                if (!shortfallBloodSpreading &&
                    ((bodyOnFloor && shortfallPhaseElapsed >= 1.90f) || shortfallPhaseElapsed >= 2.55f))
                {
                    AnchorFallenBodyCenterFromBones();
                    shortfallBloodSpreading = true;
                    shortfallBloodElapsed = 0f;
                }

                Vector3 fallenTarget = shortfallFallenTorsoCenter + Vector3.up * 0.30f;
                if (shortfallEnforcers.Length > 0 && shortfallEnforcers[0].Anim != null &&
                    shortfallEnforcers[0].Anim.CanShow(NpcAnimationState.Point))
                {
                    shortfallEnforcers[0].Anim.Show(NpcAnimationState.Point, fallenTarget, 1f);
                }
                yield return null;
            }

            // 몸이 완전히 쓰러진 최종 좌표로 핏자국·오버헤드 카메라 앵커 확정
            AnchorFallenBodyCenterFromBones();
            RefreshShortfallOverheadCameraPreset();

            // Phase 4: 양복 조직원들이 뒤돌아 편의점 출입문으로 유유히 천천히 퇴장
            shortfallPhase = 4;
            shortfallPhaseElapsed = 0f;
            const float exitWalkDuration = 6.40f;

            for (int i = 0; i < shortfallEnforcers.Length; i++)
            {
                if (shortfallEnforcers[i].Animator != null) shortfallEnforcers[i].Animator.speed = 0.80f;
                ShowPreferredAnimation(shortfallEnforcers[i].Anim, NpcAnimationState.Walk, NpcAnimationState.Idle);
            }

            while (shortfallPhaseElapsed < exitWalkDuration)
            {
                float dt = Time.unscaledDeltaTime;
                shortfallPhaseElapsed += dt;

                for (int i = 0; i < shortfallEnforcers.Length; i++)
                {
                    ShortfallEnforcerActor enforcer = shortfallEnforcers[i];
                    if (enforcer.Root == null || enforcer.ExitWaypoints == null || enforcer.ExitWaypoints.Length == 0) continue;

                    float actorDuration = Mathf.Max(0.8f, exitWalkDuration - enforcer.ExitDelay);
                    float rawT = Mathf.Clamp01((shortfallPhaseElapsed - enforcer.ExitDelay) / actorDuration);
                    Vector3 pos = EvaluatePolyline(enforcer.ExitWaypoints, rawT, out Vector3 tangent);
                    enforcer.Root.position = pos;

                    tangent.y = 0f;
                    if (tangent.sqrMagnitude > 0.001f)
                    {
                        Quaternion targetRot = Quaternion.LookRotation(tangent.normalized, Vector3.up);
                        enforcer.Root.rotation = Quaternion.Slerp(enforcer.Root.rotation, targetRot, dt * 8.0f);
                    }

                    // 마지막 조직원이 문지방을 통과할 때 차가운 퇴장 벨소리 1회 재생
                    if (i == shortfallEnforcers.Length - 1 && !shortfallDoorExitChimePlayed &&
                        rawT > 0.35f &&
                        Vector3.Distance(new Vector3(pos.x, 0f, pos.z), new Vector3(shortfallDoorPos.x, 0f, shortfallDoorPos.z)) < 1.15f)
                    {
                        shortfallDoorExitChimePlayed = true;
                        PlayShortfallDoorChime(0.65f);
                    }
                }

                yield return null;
            }

            for (int i = 0; i < shortfallEnforcers.Length; i++)
            {
                if (shortfallEnforcers[i].Root != null)
                {
                    shortfallEnforcers[i].Root.gameObject.SetActive(false);
                }
            }

            // Phase 5: 조직원 퇴장 완료 → 내 시체 바로 위 탑다운(오버헤드) 시점으로 전환해 천천히 위로 올라가며 시체와 번지는 피를 조명
            AnchorFallenBodyCenterFromBones();
            shortfallPhase = 5;
            shortfallPhaseElapsed = 0f;
            shortfallOverheadCutApplied = false;
            shortfallOverheadElapsed = 0f;
            RefreshShortfallOverheadCameraPreset();

            shortfallSequenceCoroutine = null;
        }

        private void UpdateTargetShortfall(float dt)
        {
            // 총구 섬광 감쇠
            if (shortfallMuzzleFlashRemaining > 0f)
            {
                shortfallMuzzleFlashRemaining = Mathf.Max(0f, shortfallMuzzleFlashRemaining - dt);
                bool flashOn = shortfallMuzzleFlashRemaining > 0f;
                float flashIntensity = flashOn ? (shortfallMuzzleFlashRemaining / 0.15f) * 28f : 0f;
                if (shortfallEnforcers.Length > 0)
                {
                    if (shortfallEnforcers[0].MuzzleFlashObj != null) shortfallEnforcers[0].MuzzleFlashObj.SetActive(flashOn);
                    if (shortfallEnforcers[0].MuzzleFlashLight != null) shortfallEnforcers[0].MuzzleFlashLight.intensity = flashIntensity;
                }
            }

            // 붉은 피격 화면 플래시 감쇠
            if (shortfallImpactFlashAlpha > 0f)
            {
                shortfallImpactFlashAlpha = Mathf.Max(0f, shortfallImpactFlashAlpha - dt * 0.90f);
                if (shortfallImpactFlashImg != null)
                {
                    shortfallImpactFlashImg.color = new Color(0.75f, 0.04f, 0.04f, shortfallImpactFlashAlpha);
                }
            }

            // 쓰러진 뒤 바닥 핏자국 지속 번짐 업데이트
            UpdateShortfallBloodSpread(dt);

            if (autoPlayCinematic)
            {
                if (shortfallPhase < 5)
                {
                    // Phase 0~4: 불필요한 카메라 이동 없이 사장님 + 들어오고 쏘고 나가는 조직원 전체가 또렷이 보이는 고정 시점
                    endingCamera.fieldOfView = 55f;
                    endingCamera.transform.position = sMainStaticCamPos;
                    endingCamera.transform.LookAt(sMainStaticLook);
                }
                else
                {
                    // Phase 5: 조직원 퇴장 직후 시체 위에서 천천히 약간 위로 상승하며 내가 점점 조금씩 작아지는 탑다운 컷
                    if (!shortfallOverheadCutApplied)
                    {
                        shortfallOverheadCutApplied = true;
                        shortfallOverheadElapsed = 0f;
                        RefreshShortfallOverheadCameraPreset();
                    }

                    shortfallOverheadElapsed += dt;
                    float riseT = Mathf.Clamp01(shortfallOverheadElapsed / 12.0f);
                    float riseEase = riseT * riseT * (3f - 2f * riseT);

                    float startHeight = Mathf.Clamp(shortfallOverheadHeight - 0.56f, 1.80f, 2.18f);
                    float endHeight = Mathf.Min(shortfallCeilingY - shortfallIndoorFloorY - 0.20f, startHeight + 0.56f);
                    float currentHeight = Mathf.Lerp(startHeight, endHeight, riseEase);

                    Vector3 camPos = new Vector3(
                        sOverheadCamPos.x,
                        shortfallIndoorFloorY + currentHeight,
                        sOverheadCamPos.z);

                    endingCamera.fieldOfView = Mathf.Lerp(48f, 54f, riseEase);
                    endingCamera.transform.position = camPos;
                    endingCamera.transform.LookAt(sOverheadLook);
                }
            }
            else if (manualShotIndex > 0)
            {
                Vector3 targetPos = sOverheadCamPos;
                Vector3 targetLook = sOverheadLook;
                float targetFov = 52f;
                if (manualShotIndex == 2)
                {
                    targetPos = sMainStaticCamPos;
                    targetLook = sMainStaticLook;
                    targetFov = 55f;
                }
                else if (manualShotIndex == 3)
                {
                    targetPos = sCloseStandoffCamPos;
                    targetLook = sCloseStandoffLook;
                    targetFov = 50f;
                }

                endingCamera.fieldOfView = targetFov;
                endingCamera.transform.position = targetPos;
                endingCamera.transform.LookAt(targetLook);
            }

            if (shortfallShakeTime > 0f)
            {
                shortfallShakeTime = Mathf.Max(0f, shortfallShakeTime - dt);
                float amp = shortfallShakeMagnitude * Mathf.Clamp01(shortfallShakeTime / 0.40f);
                endingCamera.transform.position += Random.insideUnitSphere * amp;
            }
        }

        private void KeepShortfallFallenBossAboveFloor()
        {
            if (shortfallBossVisualRoot == null || shortfallBossAnimator == null || !shortfallBossAnimator.isHuman)
            {
                return;
            }

            // 매 프레임 기본 서있던 높이 기준으로 복원 후 현재 본들의 바닥 침투 깊이를 정확히 보정 (누적 드리프트 방지)
            Vector3 baseLocal = shortfallBossVisualRoot.localPosition;
            baseLocal.y = shortfallBossStandingVisualY;
            shortfallBossVisualRoot.localPosition = baseLocal;

            float scale = Mathf.Clamp(shortfallBossAnimator.humanScale, 0.7f, 1.4f);
            float floorClearanceY = shortfallIndoorFloorY + 0.030f;

            // 쓰러짐 모션에서 팔꿈치·손목·손가락·발목이 몸통보다 아래로 꺾이며 바닥 타일/핏자국 속으로 파묻히지 않도록
            // 바닥 면 아래로 내려간 사지 끝 본들만 월드 수직 방향으로 자연스럽게 들어 올린다.
            ClampHumanArmChainAboveFloor(
                shortfallBossAnimator,
                isLeft: true,
                minElbowY: floorClearanceY + 0.072f * scale,
                minHandY: floorClearanceY + 0.068f * scale,
                minFingerY: floorClearanceY + 0.046f * scale);
            ClampHumanArmChainAboveFloor(
                shortfallBossAnimator,
                isLeft: false,
                minElbowY: floorClearanceY + 0.072f * scale,
                minHandY: floorClearanceY + 0.068f * scale,
                minFingerY: floorClearanceY + 0.046f * scale);

            LiftLimbSegmentAboveFloor(
                shortfallBossAnimator.GetBoneTransform(HumanBodyBones.LeftLowerLeg),
                shortfallBossAnimator.GetBoneTransform(HumanBodyBones.LeftFoot),
                floorClearanceY + 0.072f * scale);
            LiftLimbSegmentAboveFloor(
                shortfallBossAnimator.GetBoneTransform(HumanBodyBones.RightLowerLeg),
                shortfallBossAnimator.GetBoneTransform(HumanBodyBones.RightFoot),
                floorClearanceY + 0.072f * scale);

            float lift = 0f;

            (HumanBodyBones bone, float radius)[] supports =
            {
                (HumanBodyBones.Head, 0.145f),
                (HumanBodyBones.Chest, 0.135f),
                (HumanBodyBones.Spine, 0.125f),
                (HumanBodyBones.Hips, 0.115f),
                (HumanBodyBones.LeftUpperArm, 0.078f),
                (HumanBodyBones.RightUpperArm, 0.078f),
                (HumanBodyBones.LeftLowerArm, 0.068f),
                (HumanBodyBones.RightLowerArm, 0.068f),
                (HumanBodyBones.LeftHand, 0.066f),
                (HumanBodyBones.RightHand, 0.066f),
                (HumanBodyBones.LeftThumbDistal, 0.042f),
                (HumanBodyBones.RightThumbDistal, 0.042f),
                (HumanBodyBones.LeftIndexDistal, 0.042f),
                (HumanBodyBones.RightIndexDistal, 0.042f),
                (HumanBodyBones.LeftMiddleDistal, 0.042f),
                (HumanBodyBones.RightMiddleDistal, 0.042f),
                (HumanBodyBones.LeftLittleDistal, 0.042f),
                (HumanBodyBones.RightLittleDistal, 0.042f),
                (HumanBodyBones.LeftLowerLeg, 0.075f),
                (HumanBodyBones.RightLowerLeg, 0.075f),
                (HumanBodyBones.LeftFoot, 0.072f),
                (HumanBodyBones.RightFoot, 0.072f),
                (HumanBodyBones.LeftToes, 0.052f),
                (HumanBodyBones.RightToes, 0.052f)
            };

            for (int i = 0; i < supports.Length; i++)
            {
                Transform b = shortfallBossAnimator.GetBoneTransform(supports[i].bone);
                if (b == null) continue;
                float needed = (floorClearanceY + supports[i].radius * scale) - b.position.y;
                if (needed > lift) lift = needed;
            }

            // 팔뚝/정강이 중간 살 두께가 바닥을 뚫지 않도록 양쪽 관절 중간점도 보정
            lift = Mathf.Max(lift, ComputeSegmentMidpointLift(
                shortfallBossAnimator.GetBoneTransform(HumanBodyBones.LeftLowerArm),
                shortfallBossAnimator.GetBoneTransform(HumanBodyBones.LeftHand),
                floorClearanceY + 0.066f * scale));
            lift = Mathf.Max(lift, ComputeSegmentMidpointLift(
                shortfallBossAnimator.GetBoneTransform(HumanBodyBones.RightLowerArm),
                shortfallBossAnimator.GetBoneTransform(HumanBodyBones.RightHand),
                floorClearanceY + 0.066f * scale));
            lift = Mathf.Max(lift, ComputeSegmentMidpointLift(
                shortfallBossAnimator.GetBoneTransform(HumanBodyBones.LeftLowerLeg),
                shortfallBossAnimator.GetBoneTransform(HumanBodyBones.LeftFoot),
                floorClearanceY + 0.072f * scale));
            lift = Mathf.Max(lift, ComputeSegmentMidpointLift(
                shortfallBossAnimator.GetBoneTransform(HumanBodyBones.RightLowerLeg),
                shortfallBossAnimator.GetBoneTransform(HumanBodyBones.RightFoot),
                floorClearanceY + 0.072f * scale));

            if (lift > 0.001f)
            {
                shortfallBossVisualRoot.localPosition = new Vector3(
                    baseLocal.x,
                    shortfallBossStandingVisualY + Mathf.Min(lift, 0.45f),
                    baseLocal.z);
            }
        }

        private static readonly HumanBodyBones[] LeftFingerClearanceBones =
        {
            HumanBodyBones.LeftThumbDistal,
            HumanBodyBones.LeftIndexDistal,
            HumanBodyBones.LeftMiddleDistal,
            HumanBodyBones.LeftRingDistal,
            HumanBodyBones.LeftLittleDistal,
            HumanBodyBones.LeftIndexProximal,
            HumanBodyBones.LeftMiddleProximal
        };

        private static readonly HumanBodyBones[] RightFingerClearanceBones =
        {
            HumanBodyBones.RightThumbDistal,
            HumanBodyBones.RightIndexDistal,
            HumanBodyBones.RightMiddleDistal,
            HumanBodyBones.RightRingDistal,
            HumanBodyBones.RightLittleDistal,
            HumanBodyBones.RightIndexProximal,
            HumanBodyBones.RightMiddleProximal
        };

        private static void ClampHumanArmChainAboveFloor(
            Animator animator,
            bool isLeft,
            float minElbowY,
            float minHandY,
            float minFingerY)
        {
            Transform upperArm = animator.GetBoneTransform(isLeft ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
            Transform lowerArm = animator.GetBoneTransform(isLeft ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
            Transform hand = animator.GetBoneTransform(isLeft ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);

            LiftLimbSegmentAboveFloor(upperArm, lowerArm, minElbowY);
            LiftLimbSegmentAboveFloor(lowerArm, hand, minHandY);

            if (hand == null) return;

            HumanBodyBones[] fingerBones = isLeft ? LeftFingerClearanceBones : RightFingerClearanceBones;

            Transform lowestFinger = null;
            float lowestY = float.MaxValue;
            for (int i = 0; i < fingerBones.Length; i++)
            {
                Transform f = animator.GetBoneTransform(fingerBones[i]);
                if (f != null && f.position.y < lowestY)
                {
                    lowestY = f.position.y;
                    lowestFinger = f;
                }
            }

            if (lowestFinger != null && lowestY < minFingerY)
            {
                LiftLimbSegmentAboveFloor(hand, lowestFinger, minFingerY);
            }
        }

        private static void LiftLimbSegmentAboveFloor(
            Transform pivotBone,
            Transform tipBone,
            float minTipWorldY)
        {
            if (pivotBone == null || tipBone == null) return;
            float deficit = minTipWorldY - tipBone.position.y;
            if (deficit <= 0.0005f) return;

            Vector3 seg = tipBone.position - pivotBone.position;
            float len = seg.magnitude;
            if (len < 0.01f) return;

            float targetDeltaY = Mathf.Clamp(seg.y + deficit, -len * 0.96f, len * 0.96f);
            Vector3 horiz = new Vector3(seg.x, 0f, seg.z);
            float targetHorizLen = Mathf.Sqrt(Mathf.Max(0.000001f, len * len - targetDeltaY * targetDeltaY));
            Vector3 targetDir = horiz.sqrMagnitude > 0.00001f
                ? horiz.normalized * targetHorizLen + Vector3.up * targetDeltaY
                : Vector3.up * Mathf.Sign(targetDeltaY);

            Quaternion worldDelta = Quaternion.FromToRotation(seg / len, targetDir.normalized);
            pivotBone.rotation = worldDelta * pivotBone.rotation;
        }

        private static float ComputeSegmentMidpointLift(Transform a, Transform b, float minMidY)
        {
            if (a == null || b == null) return 0f;
            float midY = (a.position.y + b.position.y) * 0.5f;
            return Mathf.Max(0f, minMidY - midY);
        }

        private static float GroundStandingCharacterToFloor(
            Transform root,
            Transform visualRoot,
            Animator animator,
            float floorY)
        {
            if (root == null || visualRoot == null) return 0f;

            float lowestY = float.MaxValue;
            if (animator != null && animator.isHuman)
            {
                Transform leftToe = animator.GetBoneTransform(HumanBodyBones.LeftToes);
                Transform rightToe = animator.GetBoneTransform(HumanBodyBones.RightToes);
                Transform leftFoot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
                Transform rightFoot = animator.GetBoneTransform(HumanBodyBones.RightFoot);
                float scale = Mathf.Clamp(animator.humanScale, 0.7f, 1.4f);

                if (leftToe != null) lowestY = Mathf.Min(lowestY, leftToe.position.y - 0.032f * scale);
                if (rightToe != null) lowestY = Mathf.Min(lowestY, rightToe.position.y - 0.032f * scale);
                if (leftFoot != null) lowestY = Mathf.Min(lowestY, leftFoot.position.y - 0.065f * scale);
                if (rightFoot != null) lowestY = Mathf.Min(lowestY, rightFoot.position.y - 0.065f * scale);
            }

            if (lowestY >= float.MaxValue * 0.5f)
            {
                Bounds b = CalculateWorldBounds(visualRoot.gameObject);
                if (b.size.sqrMagnitude > 0.001f)
                {
                    lowestY = b.min.y;
                }
            }

            if (lowestY >= float.MaxValue * 0.5f) return 0f;

            float offsetY = Mathf.Clamp(floorY - lowestY, -0.22f, 0.22f);
            Vector3 lp = visualRoot.localPosition;
            visualRoot.localPosition = new Vector3(lp.x, lp.y + offsetY, lp.z);
            return visualRoot.localPosition.y;
        }

        private static float ResolveIndoorFloorSurfaceY(Vector3 samplePos, StoreLayoutInfo layout)
        {
            GameObject mapRoot = GameObject.Find("ConvenienceStore_Map");
            if (mapRoot != null)
            {
                Transform floorTr = mapRoot.transform.Find("Architecture/Floor");
                if (floorTr != null)
                {
                    Collider floorCol = floorTr.GetComponentInChildren<Collider>();
                    if (floorCol != null)
                    {
                        Ray ray = new Ray(new Vector3(samplePos.x, 2.0f, samplePos.z), Vector3.down);
                        if (floorCol.Raycast(ray, out RaycastHit hit, 4.0f))
                        {
                            return hit.point.y;
                        }
                    }

                    Renderer floorRend = floorTr.GetComponentInChildren<Renderer>();
                    if (floorRend != null)
                    {
                        return Mathf.Clamp(floorRend.bounds.max.y, -0.05f, 0.15f);
                    }
                }
            }

            return Mathf.Clamp(layout.FloorBounds.max.y, -0.05f, 0.15f);
        }

        private void DriveBossShelfStockingPose(float elapsed)
        {
            if (shortfallBossRoot != null)
            {
                shortfallBossRoot.rotation = shortfallBossWorkRot;
            }
            if (shortfallBossAnim == null) return;
            if (shortfallBossAnim.CanShow(NpcAnimationState.Stock))
            {
                float progress = Mathf.Repeat(elapsed * 0.62f, 1f);
                shortfallBossAnim.Show(NpcAnimationState.Stock, shortfallBossWorkLookPos, progress);
            }
            else
            {
                ShowPreferredAnimation(shortfallBossAnim, NpcAnimationState.Wait, NpcAnimationState.Idle);
            }
        }

        private bool IsShortfallBossOnFloor()
        {
            if (shortfallBossAnimator == null || !shortfallBossAnimator.isHuman) return false;
            Transform chest = shortfallBossAnimator.GetBoneTransform(HumanBodyBones.Chest)
                ?? shortfallBossAnimator.GetBoneTransform(HumanBodyBones.Spine);
            return chest != null && chest.position.y <= shortfallIndoorFloorY + 0.42f;
        }

        private void AnchorFallenBodyCenterFromBones()
        {
            if (shortfallBossRoot == null) return;

            Vector3 torsoPos = shortfallBossWorkPos + shortfallBossFallForwardDir * 0.85f;
            Vector3 bodyMidPos = shortfallBossWorkPos + shortfallBossFallForwardDir * 0.68f;

            if (shortfallBossAnimator != null && shortfallBossAnimator.isHuman)
            {
                Transform chest = shortfallBossAnimator.GetBoneTransform(HumanBodyBones.Chest);
                Transform spine = shortfallBossAnimator.GetBoneTransform(HumanBodyBones.Spine);
                Transform hips = shortfallBossAnimator.GetBoneTransform(HumanBodyBones.Hips);
                Transform head = shortfallBossAnimator.GetBoneTransform(HumanBodyBones.Head);

                // 피 웅덩이 중심: 총을 맞은 가슴/상체 바로 아래 (Chest ~ Spine 중간, Head 쪽으로 소량 치우침)
                if (chest != null)
                {
                    torsoPos = chest.position;
                    if (spine != null)
                    {
                        torsoPos = Vector3.Lerp(spine.position, chest.position, 0.72f);
                    }
                    if (head != null)
                    {
                        torsoPos = Vector3.Lerp(torsoPos, head.position, 0.14f);
                    }
                }
                else if (spine != null)
                {
                    torsoPos = spine.position;
                }
                else if (hips != null)
                {
                    torsoPos = hips.position;
                }

                // 오버헤드 카메라 프레이밍 중심: 머리~상체~골반이 화면 한가운데 균형 있게 잡히도록 계산
                if (hips != null && chest != null)
                {
                    bodyMidPos = Vector3.Lerp(hips.position, chest.position, 0.58f);
                }
                else
                {
                    bodyMidPos = torsoPos;
                }
            }

            torsoPos.y = shortfallIndoorFloorY;
            bodyMidPos.y = shortfallIndoorFloorY;
            shortfallFallenTorsoCenter = torsoPos;
            shortfallFallenBodyCenter = bodyMidPos;

            if (shortfallBloodPrimaryTr != null)
            {
                shortfallBloodPrimaryTr.position = new Vector3(torsoPos.x, shortfallIndoorFloorY + 0.010f, torsoPos.z);
            }
            if (shortfallBloodSecondaryTr != null)
            {
                Vector3 rightDir = new Vector3(-shortfallBossFallForwardDir.z, 0f, shortfallBossFallForwardDir.x);
                Vector3 lobeOffset = shortfallBossFallForwardDir * 0.10f + rightDir * 0.13f;
                shortfallBloodSecondaryTr.position = new Vector3(torsoPos.x + lobeOffset.x, shortfallIndoorFloorY + 0.013f, torsoPos.z + lobeOffset.z);
            }
            if (shortfallOverheadBodyLight != null)
            {
                shortfallOverheadBodyLight.transform.position = new Vector3(bodyMidPos.x, shortfallCeilingY - 0.25f, bodyMidPos.z);
            }
        }

        private void RefreshShortfallOverheadCameraPreset()
        {
            sOverheadLook = shortfallFallenBodyCenter + Vector3.up * 0.06f;
            sOverheadCamPos = shortfallFallenBodyCenter + new Vector3(0.05f, shortfallOverheadHeight, -0.14f);
        }

        private void BuildShortfallBloodPoolVisuals(Transform parent, Vector3 bodyCenter)
        {
            shortfallUsesSpillBloodShader = false;
            Material baseSpillMat = Resources.Load<Material>("Spills/Mat_DirtyWaterSpill");
            Shader spillShader = (baseSpillMat != null ? baseSpillMat.shader : null)
                ?? Resources.Load<Shader>("Spills/URP_DirtyWaterSpill")
                ?? Shader.Find("ConvenienceStore/URP_DirtyWaterSpill");
            Texture2D spillAtlas = (baseSpillMat != null && baseSpillMat.HasProperty("_SplatterAtlas")
                ? baseSpillMat.GetTexture("_SplatterAtlas") as Texture2D
                : null)
                ?? Resources.Load<Texture2D>("Spills/Tex_FloorSpillSplatterAtlas");

            if (spillShader != null && spillAtlas != null)
            {
                shortfallUsesSpillBloodShader = true;
                // Variant 1(우상단 타일)은 UV 정중앙(0.5, 0.5)에 원형으로 정렬되어 상체 바로 아래에서 정확히 동심원 형태로 번짐
                shortfallBloodPrimaryMat = CreateSpillBloodMaterial(spillShader, spillAtlas, variantIndex: 1f, mirrorFlip: 1f, seed: 1.37f);
                shortfallBloodSecondaryMat = CreateSpillBloodMaterial(spillShader, spillAtlas, variantIndex: 1f, mirrorFlip: -1f, seed: 4.91f);
            }
            else
            {
                Texture2D bloodTex = CreateProceduralBloodPoolTexture();
                shortfallBloodPrimaryMat = CreateBloodPoolMaterial(bloodTex, new Color(1f, 1f, 1f, 0f));
                shortfallBloodSecondaryMat = CreateBloodPoolMaterial(bloodTex, new Color(0.92f, 0.92f, 0.92f, 0f));
            }

            GameObject primary = GameObject.CreatePrimitive(PrimitiveType.Quad);
            primary.name = "Shortfall_BloodPool_Primary";
            primary.transform.SetParent(parent, false);
            primary.transform.position = new Vector3(bodyCenter.x, shortfallIndoorFloorY + 0.010f, bodyCenter.z);
            primary.transform.rotation = Quaternion.Euler(90f, 18f, 0f);
            primary.transform.localScale = new Vector3(0.42f, 0.42f, 1f);
            Collider pCol = primary.GetComponent<Collider>();
            if (pCol != null) Destroy(pCol);
            Renderer pRend = primary.GetComponent<Renderer>();
            if (pRend != null)
            {
                pRend.sharedMaterial = shortfallBloodPrimaryMat;
                pRend.shadowCastingMode = ShadowCastingMode.Off;
            }
            primary.SetActive(false);
            shortfallBloodPrimaryTr = primary.transform;

            GameObject secondary = GameObject.CreatePrimitive(PrimitiveType.Quad);
            secondary.name = "Shortfall_BloodPool_Secondary";
            secondary.transform.SetParent(parent, false);
            secondary.transform.position = new Vector3(bodyCenter.x + 0.12f, shortfallIndoorFloorY + 0.013f, bodyCenter.z + 0.10f);
            secondary.transform.rotation = Quaternion.Euler(90f, 128f, 0f);
            secondary.transform.localScale = new Vector3(0.32f, 0.32f, 1f);
            Collider sCol = secondary.GetComponent<Collider>();
            if (sCol != null) Destroy(sCol);
            Renderer sRend = secondary.GetComponent<Renderer>();
            if (sRend != null)
            {
                sRend.sharedMaterial = shortfallBloodSecondaryMat;
                sRend.shadowCastingMode = ShadowCastingMode.Off;
            }
            secondary.SetActive(false);
            shortfallBloodSecondaryTr = secondary.transform;
        }

        private void ResetShortfallBloodPoolVisuals()
        {
            if (shortfallBloodPrimaryTr != null)
            {
                shortfallBloodPrimaryTr.position = new Vector3(shortfallFallenTorsoCenter.x, shortfallIndoorFloorY + 0.010f, shortfallFallenTorsoCenter.z);
                shortfallBloodPrimaryTr.localScale = new Vector3(0.20f, 0.20f, 1f);
                shortfallBloodPrimaryTr.gameObject.SetActive(false);
            }
            if (shortfallBloodSecondaryTr != null)
            {
                shortfallBloodSecondaryTr.position = new Vector3(shortfallFallenTorsoCenter.x + 0.12f, shortfallIndoorFloorY + 0.013f, shortfallFallenTorsoCenter.z + 0.10f);
                shortfallBloodSecondaryTr.localScale = new Vector3(0.16f, 0.16f, 1f);
                shortfallBloodSecondaryTr.gameObject.SetActive(false);
            }

            if (shortfallUsesSpillBloodShader)
            {
                if (shortfallBloodPrimaryMat != null) shortfallBloodPrimaryMat.SetFloat("_SpreadProgress", 0.01f);
                if (shortfallBloodSecondaryMat != null) shortfallBloodSecondaryMat.SetFloat("_SpreadProgress", 0.01f);
            }
            else
            {
                SetBloodMaterialAlpha(shortfallBloodPrimaryMat, 1f, 0f);
                SetBloodMaterialAlpha(shortfallBloodSecondaryMat, 0.92f, 0f);
            }
        }

        private void UpdateShortfallBloodSpread(float dt)
        {
            if (!shortfallBloodSpreading) return;
            shortfallBloodElapsed += dt;

            // 1차 메인 핏자국: 쓰러진 뒤 16.5초에 걸쳐 아주 천천히, 점성 있게 상체 아래에서 바닥으로 배어 번져나감
            float u1 = Mathf.Clamp01(shortfallBloodElapsed / 16.5f);
            float ease1 = 1f - Mathf.Pow(1f - u1, 1.85f);
            float size1 = Mathf.Lerp(0.20f, 1.95f, ease1);
            if (shortfallBloodPrimaryTr != null)
            {
                if (!shortfallBloodPrimaryTr.gameObject.activeSelf) shortfallBloodPrimaryTr.gameObject.SetActive(true);
                shortfallBloodPrimaryTr.localScale = new Vector3(size1, size1 * 0.94f, 1f);
            }

            if (shortfallUsesSpillBloodShader)
            {
                if (shortfallBloodPrimaryMat != null)
                {
                    float spread1 = Mathf.Lerp(0.02f, 1.0f, Mathf.Clamp01(shortfallBloodElapsed / 12.5f));
                    shortfallBloodPrimaryMat.SetFloat("_SpreadProgress", spread1);
                }
            }
            else
            {
                float alpha1 = Mathf.Clamp01(shortfallBloodElapsed / 1.8f) * 0.96f;
                SetBloodMaterialAlpha(shortfallBloodPrimaryMat, 1f, alpha1);
            }

            // 2차 보조 혈흔 엽(lobe): 2.8초 뒤부터 서서히 비대칭으로 번짐
            float t2 = Mathf.Max(0f, shortfallBloodElapsed - 2.8f);
            if (t2 > 0f && shortfallBloodSecondaryTr != null)
            {
                if (!shortfallBloodSecondaryTr.gameObject.activeSelf) shortfallBloodSecondaryTr.gameObject.SetActive(true);
                float u2 = Mathf.Clamp01(t2 / 15.0f);
                float ease2 = 1f - Mathf.Pow(1f - u2, 1.80f);
                float size2 = Mathf.Lerp(0.16f, 1.42f, ease2);
                shortfallBloodSecondaryTr.localScale = new Vector3(size2, size2 * 0.88f, 1f);

                if (shortfallUsesSpillBloodShader)
                {
                    if (shortfallBloodSecondaryMat != null)
                    {
                        float spread2 = Mathf.Lerp(0.02f, 1.0f, Mathf.Clamp01(t2 / 12.0f));
                        shortfallBloodSecondaryMat.SetFloat("_SpreadProgress", spread2);
                    }
                }
                else
                {
                    float alpha2 = Mathf.Clamp01(t2 / 2.2f) * 0.90f;
                    SetBloodMaterialAlpha(shortfallBloodSecondaryMat, 0.92f, alpha2);
                }
            }
        }

        private Material CreateSpillBloodMaterial(Shader spillShader, Texture2D splatterAtlas, float variantIndex, float mirrorFlip, float seed)
        {
            Material mat = new Material(spillShader) { name = $"Runtime_ShortfallBlood_{variantIndex}" };
            mat.SetTexture("_SplatterAtlas", splatterAtlas);
            mat.SetFloat("_VariantIndex", variantIndex);
            mat.SetFloat("_MirrorFlip", mirrorFlip);
            mat.SetFloat("_Seed", seed);
            // 실내 천장 조명 아래에서도 분홍빛이 아닌 묵직한 검붉은 선혈로 표현
            mat.SetColor("_MainColor", new Color(0.42f, 0.012f, 0.016f, 0.96f));
            mat.SetColor("_DeepColor", new Color(0.18f, 0.004f, 0.006f, 0.99f));
            mat.SetColor("_EdgeColor", new Color(0.28f, 0.008f, 0.012f, 0.98f));
            mat.SetColor("_ScumColor", new Color(0.84f, 0.24f, 0.24f, 0.44f));
            mat.SetFloat("_EdgeIrregularity", 0.016f);
            mat.SetFloat("_EdgeSoftness", 0.006f);
            mat.SetFloat("_MeniscusStrength", 0.62f);
            mat.SetFloat("_SpecularStrength", 0.42f);
            mat.SetFloat("_FresnelStrength", 0.14f);
            mat.SetFloat("_SpreadProgress", 0.02f);
            mat.SetFloat("_CleanProgress", 0f);
            mat.renderQueue = (int)RenderQueue.Transparent;
            createdRuntimeAssets.Add(mat);
            return mat;
        }

        private static void SetBloodMaterialAlpha(Material mat, float rgbScale, float alpha)
        {
            if (mat == null) return;
            Color c = new Color(rgbScale, rgbScale, rgbScale, alpha);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", c);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", c);
        }

        private Texture2D CreateProceduralBloodPoolTexture()
        {
            const int sz = 256;
            Texture2D tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            Color[] pixels = new Color[sz * sz];

            Color coreDark = new Color(0.34f, 0.014f, 0.018f, 1f);
            Color midCrimson = new Color(0.64f, 0.026f, 0.034f, 1f);
            Color edgeRich = new Color(0.46f, 0.018f, 0.024f, 1f);

            for (int y = 0; y < sz; y++)
            {
                float ny = (y / (float)(sz - 1)) * 2f - 1f;
                for (int x = 0; x < sz; x++)
                {
                    float nx = (x / (float)(sz - 1)) * 2f - 1f;
                    float dist = Mathf.Sqrt(nx * nx + ny * ny);
                    float angle = Mathf.Atan2(ny, nx);

                    float lobe =
                        0.09f * Mathf.Sin(angle * 3f + 0.6f) +
                        0.06f * Mathf.Cos(angle * 5f - 1.2f) +
                        0.035f * Mathf.Sin(angle * 7f + 2.1f);
                    float n1 = Mathf.PerlinNoise(nx * 2.4f + 4.1f, ny * 2.4f + 1.7f) - 0.5f;
                    float n2 = Mathf.PerlinNoise(nx * 6.2f + 9.3f, ny * 6.2f + 5.8f) - 0.5f;

                    float edgeRadius = 0.68f + lobe + n1 * 0.22f + n2 * 0.08f;
                    float alpha = 1f - Mathf.SmoothStep(edgeRadius - 0.075f, edgeRadius + 0.018f, dist);

                    if (alpha < 0.1f)
                    {
                        float d1 = Vector2.Distance(new Vector2(nx, ny), new Vector2(0.76f, 0.24f));
                        float d2 = Vector2.Distance(new Vector2(nx, ny), new Vector2(-0.68f, -0.44f));
                        float d3 = Vector2.Distance(new Vector2(nx, ny), new Vector2(0.32f, -0.78f));
                        float drop = Mathf.Max(
                            1f - Mathf.SmoothStep(0.025f, 0.055f, d1),
                            Mathf.Max(
                                1f - Mathf.SmoothStep(0.022f, 0.048f, d2),
                                1f - Mathf.SmoothStep(0.018f, 0.042f, d3)));
                        alpha = Mathf.Max(alpha, drop * 0.85f);
                    }

                    float radial01 = Mathf.Clamp01(dist / Mathf.Max(0.15f, edgeRadius));
                    Color col = radial01 < 0.55f
                        ? Color.Lerp(coreDark, midCrimson, radial01 / 0.55f)
                        : Color.Lerp(midCrimson, edgeRich, (radial01 - 0.55f) / 0.45f);
                    col.a = Mathf.Clamp01(alpha);
                    pixels[y * sz + x] = col;
                }
            }

            tex.SetPixels(pixels);
            tex.Apply();
            createdRuntimeAssets.Add(tex);
            return tex;
        }

        private Material CreateBloodPoolMaterial(Texture2D bloodTex, Color baseColor)
        {
            // URP Lit 대신 픽셀 알파를 정확히 반영하는 Sprites/Default 폴백 사용 (사각 테두리 방지)
            Shader shader = Shader.Find("Sprites/Default")
                            ?? Shader.Find("Universal Render Pipeline/Unlit")
                            ?? Shader.Find("Standard");
            Material mat = new Material(shader);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", bloodTex);
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", bloodTex);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", baseColor);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", baseColor);
            mat.renderQueue = (int)RenderQueue.Transparent;
            createdRuntimeAssets.Add(mat);
            return mat;
        }

        private void PlayShortfallDoorChime(float volumeScale)
        {
            StoreAudioManager audio = FindAnyObjectByType<StoreAudioManager>();
            audio?.PlaySfx(StoreSfxId.StoreDoorChime, volumeScale);
        }

        private static float ResolveStoreCeilingBottomY(float floorY)
        {
            GameObject mapRoot = GameObject.Find("ConvenienceStore_Map");
            if (mapRoot != null)
            {
                Transform arch = mapRoot.transform.Find("Architecture");
                if (arch != null)
                {
                    float bestBottomY = float.MaxValue;
                    for (int i = 0; i < arch.childCount; i++)
                    {
                        Transform child = arch.GetChild(i);
                        if (child == null) continue;
                        if (child.name.IndexOf("Ceiling", StringComparison.OrdinalIgnoreCase) < 0 &&
                            child.name.IndexOf("Roof", StringComparison.OrdinalIgnoreCase) < 0)
                        {
                            continue;
                        }
                        Renderer rend = child.GetComponentInChildren<Renderer>();
                        if (rend != null && rend.bounds.min.y > floorY + 2.2f && rend.bounds.min.y < bestBottomY)
                        {
                            bestBottomY = rend.bounds.min.y;
                        }
                    }
                    if (bestBottomY < float.MaxValue)
                    {
                        return Mathf.Clamp(bestBottomY, floorY + 2.75f, floorY + 4.20f);
                    }
                }
            }
            return floorY + 3.15f;
        }

        private static Vector3 SampleShortfallNavMesh(Vector3 desired, float floorY)
        {
            Vector3 probe = new Vector3(desired.x, floorY, desired.z);
            if (NavMesh.SamplePosition(probe, out NavMeshHit hit, 2.8f, NavMesh.AllAreas))
            {
                return new Vector3(hit.position.x, floorY, hit.position.z);
            }
            return probe;
        }

        private static Vector3[] BuildIndoorDoorEnterPath(
            Vector3 startOutside,
            Vector3 doorThreshold,
            Vector3 doorInside,
            Vector3 finalIndoorStop,
            float floorY)
        {
            List<Vector3> pts = new List<Vector3>(10);
            AppendUniqueWaypoint(pts, new Vector3(startOutside.x, floorY, startOutside.z));
            AppendUniqueWaypoint(pts, new Vector3(doorThreshold.x, floorY, doorThreshold.z));
            AppendUniqueWaypoint(pts, new Vector3(doorInside.x, floorY, doorInside.z));
            AppendNavMeshSegment(pts, doorInside, finalIndoorStop, floorY);
            AppendUniqueWaypoint(pts, new Vector3(finalIndoorStop.x, floorY, finalIndoorStop.z));
            return pts.ToArray();
        }

        private static Vector3[] BuildIndoorDoorExitPath(
            Vector3 startIndoor,
            Vector3 doorInside,
            Vector3 doorThreshold,
            Vector3 exitOutside,
            float floorY)
        {
            List<Vector3> pts = new List<Vector3>(10);
            AppendUniqueWaypoint(pts, new Vector3(startIndoor.x, floorY, startIndoor.z));
            AppendNavMeshSegment(pts, startIndoor, doorInside, floorY);
            AppendUniqueWaypoint(pts, new Vector3(doorInside.x, floorY, doorInside.z));
            AppendUniqueWaypoint(pts, new Vector3(doorThreshold.x, floorY, doorThreshold.z));
            AppendUniqueWaypoint(pts, new Vector3(exitOutside.x, floorY, exitOutside.z));
            return pts.ToArray();
        }

        private static void AppendNavMeshSegment(List<Vector3> dest, Vector3 from, Vector3 to, float floorY)
        {
            NavMeshPath path = new NavMeshPath();
            Vector3 fromSample = SampleShortfallNavMesh(from, floorY);
            Vector3 toSample = SampleShortfallNavMesh(to, floorY);
            if (NavMesh.CalculatePath(fromSample, toSample, NavMesh.AllAreas, path) &&
                path.corners != null &&
                path.corners.Length >= 2)
            {
                for (int i = 0; i < path.corners.Length; i++)
                {
                    AppendUniqueWaypoint(dest, new Vector3(path.corners[i].x, floorY, path.corners[i].z));
                }
            }
        }

        private static void AppendUniqueWaypoint(List<Vector3> list, Vector3 pt)
        {
            if (list.Count > 0 && Vector3.SqrMagnitude(list[list.Count - 1] - pt) < 0.02f)
            {
                return;
            }
            list.Add(pt);
        }

        private static Vector3 EvaluatePolyline(Vector3[] points, float normalizedT, out Vector3 forward)
        {
            forward = Vector3.forward;
            if (points == null || points.Length == 0) return Vector3.zero;
            if (points.Length == 1) return points[0];

            float totalLen = 0f;
            for (int i = 0; i < points.Length - 1; i++)
            {
                totalLen += Vector3.Distance(points[i], points[i + 1]);
            }

            if (totalLen < 0.001f)
            {
                return points[points.Length - 1];
            }

            float targetDist = Mathf.Clamp01(normalizedT) * totalLen;
            float accum = 0f;
            for (int i = 0; i < points.Length - 1; i++)
            {
                Vector3 a = points[i];
                Vector3 b = points[i + 1];
                float segLen = Vector3.Distance(a, b);
                if (segLen < 0.0001f) continue;

                if (accum + segLen >= targetDist || i == points.Length - 2)
                {
                    float localT = Mathf.Clamp01((targetDist - accum) / segLen);
                    forward = (b - a).normalized;
                    return Vector3.Lerp(a, b, localT);
                }
                accum += segLen;
            }

            Vector3 tail = points[points.Length - 1] - points[points.Length - 2];
            if (tail.sqrMagnitude > 0.0001f) forward = tail.normalized;
            return points[points.Length - 1];
        }

        private Vector3 ResolveClearIndoorCameraPosition(
            Vector3 desiredPos,
            Vector3 focusPoint,
            Bounds floorBounds,
            float ceilingY)
        {
            Vector3 clamped = new Vector3(
                Mathf.Clamp(desiredPos.x, floorBounds.min.x + 0.45f, floorBounds.max.x - 0.45f),
                Mathf.Clamp(desiredPos.y, shortfallIndoorFloorY + 0.55f, ceilingY - 0.28f),
                Mathf.Clamp(desiredPos.z, floorBounds.min.z + 0.45f, floorBounds.max.z - 0.45f));

            Vector3 dir = clamped - focusPoint;
            float dist = dir.magnitude;
            if (dist < 0.35f) return clamped;

            RaycastHit[] hits = Physics.RaycastAll(focusPoint, dir / dist, dist, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            float nearestObstruction = dist;
            for (int i = 0; i < hits.Length; i++)
            {
                Transform hitTr = hits[i].transform;
                if (hitTr == null) continue;
                if (stageRoot != null && hitTr.IsChildOf(stageRoot.transform)) continue;
                if (hits[i].distance > 0.20f && hits[i].distance < nearestObstruction)
                {
                    nearestObstruction = hits[i].distance;
                }
            }

            if (nearestObstruction < dist - 0.05f)
            {
                float safeDist = Mathf.Max(0.85f, nearestObstruction - 0.28f);
                clamped = focusPoint + (dir / dist) * safeDist;
            }

            return clamped;
        }

        private void SpawnShortfallBossCharacter(
            Transform parent,
            Vector3 worldPos,
            Quaternion worldRot,
            Shader urpLit,
            out Transform actorRoot,
            out NpcCharacterAnimation anim,
            out Animator animator)
        {
            if (TrySpawnCustomizedRoleCharacter(parent, "Ending_ShortfallBoss", worldPos, worldRot,
                isEmployee: false,
                fallbackPreferredNames: new[] { "man_casual", "man_astronaut", "man_skate" },
                out GameObject rootObj, out anim, out animator))
            {
                actorRoot = rootObj.transform;
                ShowPreferredAnimation(anim, NpcAnimationState.Wait, NpcAnimationState.Idle);
                return;
            }

            Material matShirt = CreateRuntimeMat(urpLit, new Color(0.90f, 0.92f, 0.95f, 1f), 0f, 0.24f);
            Material matPants = CreateRuntimeMat(urpLit, new Color(0.18f, 0.20f, 0.26f, 1f), 0f, 0.22f);
            Material matSkin = CreateRuntimeMat(urpLit, new Color(0.95f, 0.80f, 0.67f, 1f), 0f, 0.26f);

            Transform ch = MakeGroup("Ending_ShortfallBoss_Fallback", parent).transform;
            ch.SetPositionAndRotation(worldPos, worldRot);
            actorRoot = ch;
            anim = null;
            animator = null;
            MakeCyl("Leg_L", ch, new Vector3(-0.11f, 0.44f, 0f), new Vector3(0.13f, 0.44f, 0.13f), matPants);
            MakeCyl("Leg_R", ch, new Vector3( 0.11f, 0.44f, 0f), new Vector3(0.13f, 0.44f, 0.13f), matPants);
            MakeBox("Torso", ch, new Vector3(0f, 1.12f, 0f), new Vector3(0.42f, 0.54f, 0.24f), matShirt);
            MakeSphere("Head", ch, new Vector3(0f, 1.56f, 0f), new Vector3(0.26f, 0.28f, 0.26f), matSkin);
        }

        private void SpawnSuitedEnforcerCharacter(
            Transform parent,
            string objName,
            Vector3 worldPos,
            Quaternion worldRot,
            string[] preferredPrefabs,
            bool attachHandgun,
            Material matGunMetal,
            Material matMuzzleFlash,
            Shader urpLit,
            out Transform actorRoot,
            out NpcCharacterAnimation anim,
            out Animator animator,
            out Animator gunAnimator,
            out GameObject muzzleFlashObj,
            out Light muzzleFlashLight)
        {
            gunAnimator = null;
            muzzleFlashObj = null;
            muzzleFlashLight = null;
            animator = null;

            if (TrySpawnRosterCharacter(parent, objName, worldPos, worldRot, preferredPrefabs,
                out GameObject rootObj, out anim, out animator))
            {
                actorRoot = rootObj.transform;
                ShowPreferredAnimation(anim, NpcAnimationState.Idle, NpcAnimationState.Wait);

                Transform rightHand = animator != null ? animator.GetBoneTransform(HumanBodyBones.RightHand) : null;
                if (attachHandgun && rightHand != null)
                {
                    // NpcCharacterAnimation.PoseRightHand(Point)와 동일한 손가락/손등 기저로 HandgunSocket 생성:
                    // 소켓 +Z = 총구(조준 방향), +Y = 슬라이드 상단, -Y = 손바닥 그립 (추후 총 프리팹 그대로 교체 가능)
                    Transform socket = CreateRightHandWeaponSocket(animator, rightHand);
                    Vector3 muzzleLocalPos = new Vector3(0f, 0.033f, 0.205f);
                    Vector3 muzzleLightLocalPos = new Vector3(0f, 0.033f, 0.235f);

                    GameObject externalGunPrefab = customEnforcerHandgunPrefab ?? Resources.Load<GameObject>("Endings/Weapons/Handgun");
                    if (externalGunPrefab != null)
                    {
                        GameObject gunInst = Instantiate(externalGunPrefab, socket, false);
                        gunInst.name = "HandgunAsset";
                        gunInst.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);

                        Collider[] cols = gunInst.GetComponentsInChildren<Collider>(true);
                        for (int c = 0; c < cols.Length; c++)
                        {
                            if (cols[c] != null) Destroy(cols[c]);
                        }

                        Rigidbody[] rbs = gunInst.GetComponentsInChildren<Rigidbody>(true);
                        for (int r = 0; r < rbs.Length; r++)
                        {
                            if (rbs[r] != null) Destroy(rbs[r]);
                        }

                        MonoBehaviour[] behaviours = gunInst.GetComponentsInChildren<MonoBehaviour>(true);
                        for (int b = 0; b < behaviours.Length; b++)
                        {
                            if (behaviours[b] != null) Destroy(behaviours[b]);
                        }

                        Transform barrelLocation = FindChildRecursiveByName(gunInst.transform, "Barrel_Location");
                        if (barrelLocation != null)
                        {
                            // Nokobot M1911 Handgun: 그립이 손바닥 소켓 원점에 맞물리도록 오프셋 및 스케일 정렬
                            gunInst.transform.localPosition = new Vector3(0f, -0.042f, -0.008f);
                            gunInst.transform.localScale = Vector3.one * 1.05f;
                            muzzleLocalPos = socket.InverseTransformPoint(barrelLocation.position);
                            muzzleLightLocalPos = muzzleLocalPos + new Vector3(0f, 0f, 0.03f);
                        }

                        gunAnimator = gunInst.GetComponentInChildren<Animator>(true);
                        // The director plays the prop effects. The vendor clip expects scripts removed above.
                        if (gunAnimator != null)
                            gunAnimator.fireEvents = false;
                    }
                    else
                    {
                        Transform gun = MakeGroup("HandgunProp", socket).transform;
                        gun.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);

                        GameObject grip = MakeBox("PistolGrip", gun, new Vector3(0f, -0.022f, -0.008f), new Vector3(0.028f, 0.095f, 0.042f), matGunMetal);
                        grip.transform.localEulerAngles = new Vector3(-14f, 0f, 0f);
                        MakeBox("PistolTriggerGuard", gun, new Vector3(0f, 0.006f, 0.032f), new Vector3(0.018f, 0.024f, 0.042f), matGunMetal);
                        MakeBox("PistolSlide", gun, new Vector3(0f, 0.032f, 0.058f), new Vector3(0.032f, 0.038f, 0.192f), matGunMetal);
                        MakeCyl("PistolBarrel", gun, new Vector3(0f, 0.033f, 0.158f), new Vector3(0.016f, 0.026f, 0.016f), matGunMetal).transform.localEulerAngles = new Vector3(90f, 0f, 0f);
                    }

                    muzzleFlashObj = MakeSphere("MuzzleFlash", socket, muzzleLocalPos, new Vector3(0.15f, 0.15f, 0.21f), matMuzzleFlash);
                    muzzleFlashObj.SetActive(false);
                    muzzleFlashLight = CreateLocalPointLight(socket, "MuzzleFlashLight", muzzleLightLocalPos, new Color(1.00f, 0.72f, 0.26f), 12f, 0f);
                }
                return;
            }

            Material matSuit = CreateRuntimeMat(urpLit, new Color(0.07f, 0.08f, 0.10f, 1f), 0.10f, 0.30f);
            Material matSkin = CreateRuntimeMat(urpLit, new Color(0.93f, 0.78f, 0.65f, 1f), 0f, 0.25f);
            Transform ch = MakeGroup(objName + "_Fallback", parent).transform;
            ch.SetPositionAndRotation(worldPos, worldRot);
            actorRoot = ch;
            anim = null;
            MakeCyl("Leg_L", ch, new Vector3(-0.11f, 0.44f, 0f), new Vector3(0.13f, 0.44f, 0.13f), matSuit);
            MakeCyl("Leg_R", ch, new Vector3( 0.11f, 0.44f, 0f), new Vector3(0.13f, 0.44f, 0.13f), matSuit);
            MakeBox("SuitTorso", ch, new Vector3(0f, 1.12f, 0f), new Vector3(0.44f, 0.56f, 0.25f), matSuit);
            MakeSphere("Head", ch, new Vector3(0f, 1.56f, 0f), new Vector3(0.25f, 0.27f, 0.25f), matSkin);
        }

        private static Transform CreateRightHandWeaponSocket(Animator animator, Transform rightHand)
        {
            GameObject socketObj = new GameObject("HandgunSocket");
            Transform socket = socketObj.transform;

            Transform indexBase = animator != null ? animator.GetBoneTransform(HumanBodyBones.RightIndexProximal) : null;
            Transform middleBase = animator != null ? animator.GetBoneTransform(HumanBodyBones.RightMiddleProximal) : null;
            Transform littleBase = animator != null ? animator.GetBoneTransform(HumanBodyBones.RightLittleProximal) : null;

            if (indexBase != null && middleBase != null && littleBase != null)
            {
                Vector3 fingersWorld = middleBase.position - rightHand.position;
                Vector3 acrossWorld = littleBase.position - indexBase.position;
                if (fingersWorld.sqrMagnitude > 0.00001f && acrossWorld.sqrMagnitude > 0.00001f)
                {
                    fingersWorld.Normalize();
                    Vector3 backWorld = Vector3.Cross(fingersWorld, acrossWorld);
                    if (backWorld.sqrMagnitude > 0.00001f)
                    {
                        backWorld.Normalize();
                        // 손바닥 중앙 안쪽으로 그립 중심 배치
                        Vector3 gripWorldPos = Vector3.Lerp(rightHand.position, middleBase.position, 0.62f) - backWorld * 0.026f;
                        Quaternion gripWorldRot = Quaternion.LookRotation(fingersWorld, backWorld);
                        socket.SetPositionAndRotation(gripWorldPos, gripWorldRot);
                        socket.SetParent(rightHand, true);
                        return socket;
                    }
                }
            }

            // 손가락 본이 없는 리깅용 폴백
            socket.SetParent(rightHand, false);
            socket.localPosition = new Vector3(0f, 0.06f, 0.02f);
            socket.localRotation = Quaternion.identity;
            return socket;
        }

        private AudioClip CreateProceduralGunshotClip()
        {
            const int sampleRate = 44100;
            const float duration = 0.85f;
            int totalSamples = Mathf.CeilToInt(sampleRate * duration);
            float[] data = new float[totalSamples];

            System.Random rng = new System.Random(1337);
            float lp = 0f;
            for (int i = 0; i < totalSamples; i++)
            {
                float t = i / (float)sampleRate;
                float white = (float)(rng.NextDouble() * 2.0 - 1.0);
                // 초기 18ms 날카로운 격발 파열음 + 140ms 저역 펀치 + 거리 잔향 테일
                float crackEnv = Mathf.Exp(-t * 95f);
                float boomEnv = Mathf.Exp(-t * 18f);
                float tailEnv = Mathf.Exp(-t * 5.2f) * 0.28f;
                float sub = Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(135f, 42f, Mathf.Clamp01(t * 7f)) * t) * boomEnv;

                lp = Mathf.Lerp(lp, white, 0.18f);
                float sample = white * crackEnv * 0.95f + sub * 0.72f + lp * tailEnv;
                data[i] = Mathf.Clamp(sample * 1.15f, -1f, 1f);
            }

            AudioClip clip = AudioClip.Create("ProceduralGunshot_ShortfallEnding", totalSamples, 1, sampleRate, false);
            clip.SetData(data, 0);
            createdRuntimeAssets.Add(clip);
            return clip;
        }

        // =========================================================================
        // 3. 알바 폭주 엔딩: 시한폭탄 테러 대폭발 (BadEnding2_StressOverflow)
        // =========================================================================

        private void BuildBombTerrorStage()
        {
            bombStoreLayout = ResolveStoreLayout();
            float cx = bombStoreLayout.StoreCenterX;
            float frontZ = bombStoreLayout.FrontZ;
            float doorX = bombStoreLayout.DoorX;
            float groundY = bombStoreLayout.SidewalkTopY;

            // 긴장감 넘치는 노을/저녁 분위기
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.42f, 0.25f, 0.22f);
            RenderSettings.ambientEquatorColor = new Color(0.52f, 0.30f, 0.20f);
            RenderSettings.ambientGroundColor = new Color(0.18f, 0.14f, 0.14f);
            RenderSettings.ambientIntensity = 1.0f;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = new Color(0.28f, 0.18f, 0.16f);
            RenderSettings.fogDensity = 0.013f;

            endingCamera.clearFlags = CameraClearFlags.SolidColor;
            endingCamera.backgroundColor = new Color(0.24f, 0.14f, 0.14f, 1f);
            SetSceneDirectionalLights(new Vector3(28f, -150f, 0f), new Color(0.95f, 0.58f, 0.36f), 0.72f, LightShadows.Soft);
            EnsureExteriorVisible();

            Shader urpLit = ResolveUrpLitShader();
            Material matBombRed = CreateRuntimeMat(urpLit, new Color(0.78f, 0.10f, 0.09f, 1f), 0.05f, 0.35f);
            Material matBombMetal = CreateRuntimeMat(urpLit, new Color(0.22f, 0.24f, 0.27f, 1f), 0.7f, 0.55f);
            Material matBlack = CreateRuntimeMat(urpLit, new Color(0.06f, 0.06f, 0.07f, 1f), 0.2f, 0.40f);
            Material matLedGlow = CreateRuntimeMat(urpLit, new Color(1.0f, 0.12f, 0.08f, 1f), 0f, 0.6f, new Color(1.0f, 0.10f, 0.05f) * 4.0f);
            Material matCharred = CreateRuntimeMat(urpLit, new Color(0.20f, 0.16f, 0.13f, 1f), 0f, 0.15f);
            Material matGlass = CreateRuntimeMat(urpLit, new Color(0.78f, 0.90f, 0.96f, 1f), 0.3f, 0.92f);

            // 1. 실제 편의점 출입문 앞에 시한폭탄(다이너마이트 묶음 + 점멸 LED) 설치
            Vector3 bombPos = new Vector3(doorX, groundY + 0.02f, frontZ + 0.45f);
            bombBlastLookTarget = bombPos + new Vector3(0f, 1.15f, 0f);
            BuildTimeBombProp(stageRoot.transform, bombPos, matBombRed, matBombMetal, matBlack, matLedGlow, out bombPropObj, out bombBlinkLight);

            // 2. 폭발을 등지고 기폭 스위치를 든 화난 알바생 (실제 man_paramedic 캐릭터 우선 사용!)
            Vector3 empStartPos = new Vector3(cx + 2.0f, groundY, frontZ + 4.4f);
            SpawnAngryPartTimerForBomb(stageRoot.transform, empStartPos, matBombMetal, matLedGlow, urpLit,
                out bombPartTimerRoot, out bombPartTimerAnim, out bombDetonatorArm);
            bombPartTimerInitialPos = bombPartTimerRoot.position;
            bombPartTimerInitialRot = bombPartTimerRoot.rotation;
            bombDetonatorInitialRot = bombDetonatorArm != null ? bombDetonatorArm.localRotation : Quaternion.identity;
            bombWalkExitDir = new Vector3(0.46f, 0f, 0.89f).normalized;

            // 3. 폭발 시 드러날 박살난 편의점 폐허 구조물 사전 생성 (폭발 전엔 숨김)
            BuildShatteredStoreRuins(stageRoot.transform, bombStoreLayout, urpLit);

            // 4. 폭발 파편 클러스터 (36개: 유리 파편 + 탄 벽/콘크리트 + 간판 조각)
            BuildBombDebrisCluster(stageRoot.transform, cx, bombStoreLayout.StoreWidth, frontZ, groundY, matGlass, matCharred, urpLit);

            // 5. 폭발 섬광 라이트 + 시한폭탄 고속 카운트다운 비프음 준비
            bombFlashLight = CreateWorldPointLight(stageRoot.transform, "Light_ExplosionFlash", new Vector3(cx + 1.5f, 2.6f, frontZ + 2.0f), new Color(1.0f, 0.62f, 0.22f), 28f, 0f);
            bombBeepAudioSource = stageRoot.AddComponent<AudioSource>();
            bombBeepAudioSource.spatialBlend = 0f;
            bombBeepAudioSource.playOnAwake = false;
            bombBeepAudioSource.loop = false;
            bombBeepAudioSource.ignoreListenerPause = true;
            bombBeepClip = Resources.Load<AudioClip>(TimeBombBeepAudioResourcePath);

            // 6. 카메라 샷 구성 (기폭 시 알바생이 화면 밖으로 걸어 나가고, 이후 박살난 편의점만 덩그러니 남는 구도)
            tHeroStartPos = new Vector3(cx + 1.6f, groundY + 1.55f, frontZ + 8.3f);
            tHeroMidPos = new Vector3(cx + 0.3f, groundY + 2.45f, frontZ + 11.4f);
            tHeroLonelyEndPos = new Vector3(cx - 0.6f, groundY + 2.95f, frontZ + 13.0f);
            tHeroLookTarget = new Vector3(cx + 1.1f, groundY + 1.75f, frontZ + 0.6f);
            tLonelyRuinsLookTarget = new Vector3(cx, groundY + 1.50f, frontZ - 1.2f);

            tWideShotPos = new Vector3(cx - 2.6f, groundY + 3.1f, frontZ + 12.6f);
            tWideLookTarget = new Vector3(cx + 0.2f, groundY + 1.65f, frontZ - 0.8f);

            tBombShotPos = new Vector3(doorX - 0.35f, groundY + 1.10f, frontZ + 2.55f);
            tBombLookTarget = bombPos + new Vector3(0f, 0.25f, 0f);

            endingCamera.fieldOfView = 48f;
            RestartBombSequence();
        }

        public void RestartBombSequence()
        {
            if (bombSequenceCoroutine != null)
            {
                StopCoroutine(bombSequenceCoroutine);
                bombSequenceCoroutine = null;
            }
            if (shortfallSequenceCoroutine != null)
            {
                StopCoroutine(shortfallSequenceCoroutine);
                shortfallSequenceCoroutine = null;
            }
            if (bombBeepAudioSource != null)
            {
                bombBeepAudioSource.Stop();
            }
            ResetEndingBgmForReplay(deferUntilBombDetonation: true);

            ClearSpawnedTransientEffects();
            RestoreCollapsedBombBuilding();
            if (bombRuinsRoot != null) bombRuinsRoot.SetActive(false);

            bombDetonated = false;
            bombWalkingAway = false;
            bombPartTimerExited = false;
            bombPostBlastElapsed = 0f;
            cinematicElapsed = 0f;
            bombShakeTime = 0f;

            if (bombPartTimerRoot != null)
            {
                bombPartTimerRoot.gameObject.SetActive(true);
                bombPartTimerRoot.SetPositionAndRotation(bombPartTimerInitialPos, bombPartTimerInitialRot);
            }
            if (bombDetonatorArm != null) bombDetonatorArm.localRotation = bombDetonatorInitialRot;
            ShowPreferredAnimation(bombPartTimerAnim, NpcAnimationState.Suspicious, NpcAnimationState.Idle, bombBlastLookTarget, 0f);
            if (bombPropObj != null) bombPropObj.SetActive(true);
            if (bombFlashLight != null) bombFlashLight.intensity = 0f;

            for (int i = 0; i < bombDebrisBodies.Length; i++)
            {
                Rigidbody rb = bombDebrisBodies[i];
                if (rb == null) continue;
                rb.isKinematic = true;
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
                rb.transform.position = bombDebrisInitPos[i];
                rb.transform.rotation = bombDebrisInitRot[i];
                rb.gameObject.SetActive(false);
            }

            if (manualShotIndex == 0 && endingCamera != null)
            {
                endingCamera.transform.position = tHeroStartPos;
                endingCamera.transform.LookAt(tHeroLookTarget);
            }

            bombSequenceCoroutine = StartCoroutine(BombSequenceRoutine());
        }

        private IEnumerator BombSequenceRoutine()
        {
            const float countdownSeconds = 2.2f;
            float t = 0f;

            // 페이드 인 중에는 시한폭탄 LED만 천천히 점멸하며 화면이 밝아진 뒤 카운트다운을 시작한다.
            float leadBlinkElapsed = 0f;
            while (cinematicRevealLeadRemaining > 0f)
            {
                leadBlinkElapsed += Time.unscaledDeltaTime;
                if (bombBlinkLight != null)
                {
                    bombBlinkLight.intensity = Mathf.Sin(leadBlinkElapsed * 4f * Mathf.PI) > 0f ? 6.5f : 0.2f;
                }
                yield return null;
            }

            // Phase 1: 시한폭탄 빨간 LED 가속 점멸 + 고속 비프음(폭발 직전까지만 재생) + 직원 연출
            if (bombBeepAudioSource != null && bombBeepClip != null)
            {
                bombBeepAudioSource.Stop();
                bombBeepAudioSource.clip = bombBeepClip;
                float fitPitch = bombBeepClip.length > countdownSeconds
                    ? Mathf.Clamp(bombBeepClip.length / countdownSeconds, 1.0f, 1.35f)
                    : 1.0f;
                bombBeepAudioSource.pitch = fitPitch;
                bombBeepAudioSource.volume = 0.94f * GetEffectiveEndingSfxVolume();
                bombBeepAudioSource.time = 0f;
                bombBeepAudioSource.Play();
            }

            while (t < countdownSeconds)
            {
                t += Time.unscaledDeltaTime;
                if (bombBeepAudioSource != null && bombBeepAudioSource.isPlaying)
                {
                    bombBeepAudioSource.volume = 0.94f * GetEffectiveEndingSfxVolume();
                }
                float progress = t / countdownSeconds;
                if (bombBlinkLight != null)
                {
                    float freq = Mathf.Lerp(4f, 22f, progress);
                    bombBlinkLight.intensity = Mathf.Sin(t * freq * Mathf.PI) > 0f ? 6.5f : 0.2f;
                }

                if (progress < 0.60f)
                {
                    float scanProgress = Mathf.Clamp01(progress / 0.60f);
                    ShowPreferredAnimation(bombPartTimerAnim, NpcAnimationState.Suspicious, NpcAnimationState.Idle, bombBlastLookTarget, scanProgress);
                }
                else if (progress <= 0.78f)
                {
                    float warnProgress = Mathf.InverseLerp(0.60f, 0.78f, progress);
                    ShowPreferredAnimation(bombPartTimerAnim, NpcAnimationState.Warn, NpcAnimationState.Idle, bombBlastLookTarget, warnProgress);
                }
                else
                {
                    if (bombDetonatorArm != null)
                    {
                        float lift = Mathf.InverseLerp(0.78f, 1.0f, progress);
                        bombDetonatorArm.localRotation = Quaternion.Slerp(bombDetonatorInitialRot, Quaternion.Euler(-68f, 0f, 0f), lift);
                    }
                    else if (bombPartTimerAnim != null && bombPartTimerAnim.CanShow(NpcAnimationState.Point))
                    {
                        Vector3 upForward = bombPartTimerRoot.position + new Vector3(0.25f, 1.55f, 0.85f);
                        bombPartTimerAnim.Show(NpcAnimationState.Point, upForward);
                    }
                }
                yield return null;
            }

            // Phase 2: 기폭!! 폭발 순간 시한폭탄 비프음 즉시 정지 + 연쇄 대폭발 + 건물 붕괴 + 직원 도주!
            if (bombBeepAudioSource != null && bombBeepAudioSource.isPlaying)
            {
                bombBeepAudioSource.Stop();
            }
            bombDetonated = true;
            bombWalkingAway = true;
            bombPostBlastElapsed = 0f;
            if (bombPropObj != null) bombPropObj.SetActive(false);
            ShowPreferredAnimation(bombPartTimerAnim, NpcAnimationState.FireRecoil, NpcAnimationState.Idle, bombBlastLookTarget, 0f);

            float cx = bombStoreLayout.StoreCenterX;
            float halfW = bombStoreLayout.StoreWidth * 0.5f;
            float frontZ = bombStoreLayout.FrontZ;
            float doorX = bombStoreLayout.DoorX;
            float groundY = bombStoreLayout.SidewalkTopY;

            // 1차 폭발: 출입구 정면 화염구!
            SpawnPyroTransient(prefabFireExplosion, new Vector3(doorX, groundY + 1.0f, frontZ + 0.25f), Vector3.zero, 1.75f);
            LaunchBombDebris(new Vector3(cx + 0.4f, groundY + 1.1f, frontZ - 0.5f), 780f, 14.5f);
            TriggerBombShake(1.25f, 0.34f);
            if (bombFlashLight != null) bombFlashLight.intensity = 32f;

            yield return new WaitForSecondsRealtime(0.14f);

            // 화염구 섬광 순간에 기존 멀쩡한 편의점을 숨기고 박살난 폐허 구조물로 교체!
            CollapseStoreBuildingOnDetonation();
            if (bombRuinsRoot != null) bombRuinsRoot.SetActive(true);
            DimStoreIndoorLights(0.08f);

            // 2차 연쇄 폭발: 중앙 유리창 & 지붕 붕괴 불기둥!
            SpawnPyroTransient(prefabFireExplosion, new Vector3(cx + 0.2f, groundY + 1.5f, frontZ + 0.1f), Vector3.zero, 2.05f);
            SpawnPyroTransient(prefabFlamestrike, new Vector3(cx + 1.6f, groundY + 2.2f, frontZ - 0.8f), Vector3.zero, 1.65f);
            TriggerBombShake(1.05f, 0.28f);
            if (bombFlashLight != null) bombFlashLight.intensity = 28f;

            yield return new WaitForSecondsRealtime(0.22f);

            // 3차 연쇄 폭발: 좌측 매장 붕괴!
            SpawnPyroTransient(prefabFireExplosion, new Vector3(cx - halfW * 0.45f, groundY + 1.3f, frontZ + 0.1f), Vector3.zero, 1.80f);
            TriggerBombShake(0.80f, 0.20f);

            // 잔존 불길 & 연기 (폐허 곳곳에서 연기와 잔불이 피어오름)
            SpawnPyroTransient(prefabSmallFires, new Vector3(doorX - 0.6f, groundY + 0.15f, frontZ - 0.3f), Vector3.zero, 0.90f);
            SpawnPyroTransient(prefabSmallFires, new Vector3(cx - 1.4f, groundY + 0.20f, frontZ - 1.2f), Vector3.zero, 1.05f);
            SpawnPyroTransient(prefabCampFire, new Vector3(cx - halfW * 0.42f, groundY + 0.12f, frontZ + 0.15f), Vector3.zero, 0.72f);
            SpawnPyroTransient(prefabCampFire, new Vector3(cx + 1.8f, groundY + 0.18f, frontZ - 2.2f), Vector3.zero, 0.85f);
        }

        private void UpdateBombTerror(float dt)
        {
            if (bombFlashLight != null && bombFlashLight.intensity > 0.01f)
            {
                float target = bombDetonated ? 3.2f + Mathf.PerlinNoise(Time.unscaledTime * 7f, 1.3f) * 1.8f : 0f;
                bombFlashLight.intensity = Mathf.Lerp(bombFlashLight.intensity, target, dt * 4.0f);
            }

            if (bombRuinsSparkLight != null && bombRuinsRoot != null && bombRuinsRoot.activeSelf)
            {
                float spark = Mathf.PerlinNoise(Time.unscaledTime * 23f, 7.1f);
                bombRuinsSparkLight.intensity = spark > 0.68f ? (spark - 0.68f) * 28f : 0.15f;
            }

            if (bombDetonated)
            {
                bombPostBlastElapsed += dt;
            }

            // 알바생: 폭발 직후 FireRecoil(불길에 움찔하며 뒤로 물러남) → 이후 화면 밖으로 전력 질주 도주
            if (bombWalkingAway && !bombPartTimerExited && bombPartTimerRoot != null)
            {
                if (bombPostBlastElapsed < BombFireRecoilDuration)
                {
                    float recoilProgress = Mathf.Clamp01(bombPostBlastElapsed / BombFireRecoilDuration);
                    float easedRecoil = Mathf.SmoothStep(0f, 1f, recoilProgress);
                    Vector3 toBlast = bombBlastLookTarget - bombPartTimerInitialPos;
                    toBlast.y = 0f;
                    Vector3 blastDir = toBlast.sqrMagnitude > 0.01f ? toBlast.normalized : Vector3.back;
                    Quaternion faceBlastRot = Quaternion.LookRotation(blastDir, Vector3.up);
                    bombPartTimerRoot.rotation = Quaternion.Slerp(bombPartTimerRoot.rotation, faceBlastRot, dt * 8.5f);
                    bombPartTimerRoot.position = bombPartTimerInitialPos - blastDir * (0.36f * easedRecoil);
                    ShowPreferredAnimation(bombPartTimerAnim, NpcAnimationState.FireRecoil, NpcAnimationState.Idle, bombBlastLookTarget, recoilProgress);
                }
                else
                {
                    Quaternion runRot = Quaternion.LookRotation(bombWalkExitDir, Vector3.up);
                    bombPartTimerRoot.rotation = Quaternion.Slerp(bombPartTimerRoot.rotation, runRot, dt * 7.5f);
                    bombPartTimerRoot.position += bombWalkExitDir * (4.15f * dt);
                    ShowPreferredAnimation(bombPartTimerAnim, NpcAnimationState.Run, NpcAnimationState.Walk);
                }

                // 카메라 프레임 밖으로 충분히 벗어나면 완전히 비활성화 → 박살난 편의점만 덩그러니 남음
                bool pastExitPlane = bombPartTimerRoot.position.z > bombStoreLayout.FrontZ + 14.2f ||
                                     bombPartTimerRoot.position.x > bombStoreLayout.StoreCenterX + 10.5f;
                if (pastExitPlane)
                {
                    bombPartTimerExited = true;
                    bombPartTimerRoot.gameObject.SetActive(false);
                }
            }

            Vector3 desiredPos;
            Vector3 desiredLook;
            if (manualShotIndex == 0)
            {
                if (autoPlayCinematic) cinematicElapsed += dt;
                if (cinematicElapsed < 2.4f)
                {
                    float t0 = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(cinematicElapsed / 2.4f));
                    desiredPos = Vector3.Lerp(tHeroStartPos, tHeroStartPos + new Vector3(-0.2f, 0.12f, 0.5f), t0);
                    desiredLook = tHeroLookTarget;
                }
                else if (cinematicElapsed < 6.8f)
                {
                    float t1 = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((cinematicElapsed - 2.4f) / 4.4f));
                    desiredPos = Vector3.Lerp(tHeroStartPos + new Vector3(-0.2f, 0.12f, 0.5f), tHeroMidPos, t1);
                    desiredLook = Vector3.Lerp(tHeroLookTarget, tLonelyRuinsLookTarget, t1 * 0.7f);
                }
                else
                {
                    float t2 = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((cinematicElapsed - 6.8f) / 6.0f));
                    float driftX = Mathf.Sin((cinematicElapsed - 6.8f) * 0.18f) * 0.85f;
                    desiredPos = Vector3.Lerp(tHeroMidPos, tHeroLonelyEndPos, t2) + new Vector3(driftX, 0f, 0f);
                    desiredLook = tLonelyRuinsLookTarget;
                }
            }
            else if (manualShotIndex == 1)
            {
                desiredPos = tHeroLonelyEndPos;
                desiredLook = tLonelyRuinsLookTarget;
            }
            else if (manualShotIndex == 2)
            {
                desiredPos = tWideShotPos;
                desiredLook = tWideLookTarget;
            }
            else
            {
                desiredPos = tBombShotPos;
                desiredLook = tBombLookTarget;
            }

            Vector3 shakeOffset = Vector3.zero;
            if (bombShakeTime > 0f)
            {
                bombShakeTime -= dt;
                float strength = bombShakeMagnitude * Mathf.Clamp01(bombShakeTime / 0.85f);
                shakeOffset = Random.insideUnitSphere * strength;
            }

            endingCamera.transform.position = Vector3.Lerp(endingCamera.transform.position, desiredPos, dt * 4.5f) + shakeOffset;
            Quaternion targetRot = Quaternion.LookRotation((desiredLook - endingCamera.transform.position).normalized, Vector3.up);
            endingCamera.transform.rotation = Quaternion.Slerp(endingCamera.transform.rotation, targetRot, dt * 4.5f);
        }

        private void BuildShatteredStoreRuins(Transform parent, StoreLayoutInfo layout, Shader urpLit)
        {
            bombRuinsRoot = MakeGroup("04_ShatteredStoreRuins", parent);
            float cx = layout.StoreCenterX;
            float halfW = layout.StoreWidth * 0.5f;
            float minX = layout.FloorBounds.min.x;
            float maxX = layout.FloorBounds.max.x;
            float minZ = layout.FloorBounds.min.z;
            float frontZ = layout.FrontZ;
            float groundY = layout.SidewalkTopY;

            Material matCharredConcrete = CreateRuntimeMat(urpLit, new Color(0.14f, 0.13f, 0.13f, 1f), 0.05f, 0.14f);
            Material matSootDark = CreateRuntimeMat(urpLit, new Color(0.06f, 0.05f, 0.05f, 1f), 0.02f, 0.08f);
            Material matBrokenWall = CreateRuntimeMat(urpLit, new Color(0.26f, 0.24f, 0.22f, 1f), 0.02f, 0.18f);
            Material matRebar = CreateRuntimeMat(urpLit, new Color(0.24f, 0.18f, 0.15f, 1f), 0.72f, 0.35f);
            Material matSignNavy = CreateRuntimeMat(urpLit, new Color(0.06f, 0.09f, 0.15f, 1f), 0.15f, 0.25f);
            Material matSignMint = CreateRuntimeMat(urpLit, new Color(0.08f, 0.42f, 0.36f, 1f), 0.10f, 0.25f);
            Material matSignAmber = CreateRuntimeMat(urpLit, new Color(0.48f, 0.30f, 0.08f, 1f), 0.10f, 0.25f);

            // 1. 폭발 그을음 바닥 오버레이
            MakeBox("FloorScorch_Soot", bombRuinsRoot.transform,
                new Vector3(cx, groundY + 0.025f, (minZ + frontZ) * 0.5f + 0.7f),
                new Vector3(layout.StoreWidth + 1.8f, 0.04f, (frontZ - minZ) + 3.4f),
                matSootDark);

            // 2. 부서지고 톱니처럼 찢겨나간 외벽 잔해 (좌·우·후면·전면 모서리)
            MakeBox("WallStub_LeftRear", bombRuinsRoot.transform,
                new Vector3(minX + 0.18f, groundY + 1.05f, minZ + 2.6f), new Vector3(0.36f, 2.1f, 5.2f), matBrokenWall);
            MakeBox("WallStub_LeftFront", bombRuinsRoot.transform,
                new Vector3(minX + 0.18f, groundY + 0.55f, frontZ - 1.5f), new Vector3(0.36f, 1.1f, 3.0f), matCharredConcrete);
            MakeBox("WallStub_RightRear", bombRuinsRoot.transform,
                new Vector3(maxX - 0.18f, groundY + 0.90f, minZ + 2.4f), new Vector3(0.36f, 1.8f, 4.8f), matBrokenWall);
            MakeBox("WallStub_RightFront", bombRuinsRoot.transform,
                new Vector3(maxX - 0.18f, groundY + 0.42f, frontZ - 1.4f), new Vector3(0.36f, 0.84f, 2.6f), matCharredConcrete);

            // 후면 반파 벽체 (3조각으로 쪼개진 높이)
            MakeBox("BackWall_ChunkL", bombRuinsRoot.transform,
                new Vector3(cx - halfW * 0.58f, groundY + 1.25f, minZ + 0.20f), new Vector3(halfW * 0.72f, 2.5f, 0.38f), matCharredConcrete);
            MakeBox("BackWall_ChunkMid", bombRuinsRoot.transform,
                new Vector3(cx + 0.15f, groundY + 0.72f, minZ + 0.20f), new Vector3(halfW * 0.55f, 1.44f, 0.38f), matSootDark);
            MakeBox("BackWall_ChunkR", bombRuinsRoot.transform,
                new Vector3(cx + halfW * 0.62f, groundY + 1.10f, minZ + 0.20f), new Vector3(halfW * 0.66f, 2.2f, 0.38f), matBrokenWall);

            // 전면 부서진 기둥 + 삐져나온 철근
            float[] pillarXs = { minX + 0.35f, cx - halfW * 0.36f, maxX - 0.35f };
            float[] pillarHs = { 1.45f, 0.85f, 1.20f };
            for (int i = 0; i < pillarXs.Length; i++)
            {
                MakeBox("FrontPillarStub_" + i, bombRuinsRoot.transform,
                    new Vector3(pillarXs[i], groundY + pillarHs[i] * 0.5f, frontZ - 0.05f),
                    new Vector3(0.42f, pillarHs[i], 0.42f), matCharredConcrete);
                for (int r = 0; r < 3; r++)
                {
                    GameObject bar = MakeCyl("Rebar_" + i + "_" + r, bombRuinsRoot.transform,
                        new Vector3(pillarXs[i] + (r - 1) * 0.11f, groundY + pillarHs[i] + 0.24f, frontZ - 0.05f),
                        new Vector3(0.025f, 0.30f, 0.025f), matRebar);
                    bar.transform.localEulerAngles = new Vector3((r - 1) * 18f, r * 35f, (i - 1) * 14f);
                }
            }

            // 3. 안쪽으로 주저앉아 내려앉은 붕괴 지붕 슬래브 2장
            GameObject roofL = MakeBox("CollapsedRoof_Left", bombRuinsRoot.transform,
                new Vector3(cx - halfW * 0.40f, groundY + 1.45f, (minZ + frontZ) * 0.5f - 0.4f),
                new Vector3(halfW * 1.05f, 0.24f, (frontZ - minZ) * 0.85f), matCharredConcrete);
            roofL.transform.localEulerAngles = new Vector3(16f, -5f, -15f);

            GameObject roofR = MakeBox("CollapsedRoof_Right", bombRuinsRoot.transform,
                new Vector3(cx + halfW * 0.42f, groundY + 1.12f, (minZ + frontZ) * 0.5f + 0.2f),
                new Vector3(halfW * 0.96f, 0.22f, (frontZ - minZ) * 0.78f), matSootDark);
            roofR.transform.localEulerAngles = new Vector3(19f, 7f, 13f);

            // 4. 바닥에 처박혀 두 동강 난 "24H 블랙 기업 편의점" 간판 잔해 + 스파크 라이트
            Transform fallenSignL = MakeGroup("CollapsedSign_Left", bombRuinsRoot.transform).transform;
            fallenSignL.position = new Vector3(cx - 2.3f, groundY + 0.36f, frontZ + 1.15f);
            fallenSignL.eulerAngles = new Vector3(58f, -14f, 11f);
            MakeBox("Body", fallenSignL, Vector3.zero, new Vector3(layout.StoreWidth * 0.48f, 0.76f, 0.34f), matSignNavy);
            MakeBox("Mint", fallenSignL, new Vector3(0f, 0.28f, 0.18f), new Vector3(layout.StoreWidth * 0.48f, 0.11f, 0.04f), matSignMint);
            MakeBox("Amber", fallenSignL, new Vector3(0f, -0.28f, 0.18f), new Vector3(layout.StoreWidth * 0.48f, 0.09f, 0.04f), matSignAmber);

            Transform fallenSignR = MakeGroup("CollapsedSign_Right", bombRuinsRoot.transform).transform;
            fallenSignR.position = new Vector3(cx + 3.1f, groundY + 0.48f, frontZ + 0.85f);
            fallenSignR.eulerAngles = new Vector3(42f, 21f, -19f);
            MakeBox("Body", fallenSignR, Vector3.zero, new Vector3(layout.StoreWidth * 0.42f, 0.76f, 0.34f), matSignNavy);
            MakeBox("Mint", fallenSignR, new Vector3(0f, 0.28f, 0.18f), new Vector3(layout.StoreWidth * 0.42f, 0.11f, 0.04f), matSignMint);

            bombRuinsSparkLight = CreateWorldPointLight(
                bombRuinsRoot.transform,
                "RuinsSignSparkLight",
                fallenSignL.position + new Vector3(0.4f, 0.45f, 0.3f),
                new Color(1.0f, 0.78f, 0.28f),
                7.5f,
                0f);

            // 5. 쓰러진 선반 프레임 + 콘크리트 잔해 더미 28개
            for (int s = 0; s < 4; s++)
            {
                float sx = Mathf.Lerp(minX + 2.2f, maxX - 2.2f, s / 3f);
                GameObject rack = MakeBox("BrokenShelf_" + s, bombRuinsRoot.transform,
                    new Vector3(sx, groundY + 0.42f, frontZ - 2.4f - (s % 2) * 1.4f),
                    new Vector3(1.65f, 0.85f, 0.52f), matRebar);
                rack.transform.localEulerAngles = new Vector3(28f + s * 14f, s * 37f, -22f + s * 16f);
            }

            for (int i = 0; i < 28; i++)
            {
                float angle = i * 137.5f * Mathf.Deg2Rad;
                float rx = cx + Mathf.Cos(angle) * (1.2f + (i % 7) * (halfW * 0.135f));
                float rz = frontZ - 1.2f + Mathf.Sin(angle) * 2.9f + (i % 3) * 0.65f;
                float w = 0.35f + (i % 5) * 0.22f;
                float h = 0.18f + (i % 4) * 0.16f;
                float d = 0.32f + (i % 3) * 0.24f;
                Material m = (i % 3 == 0) ? matBrokenWall : (i % 3 == 1 ? matCharredConcrete : matSootDark);
                GameObject chunk = MakeBox("RubbleChunk_" + i, bombRuinsRoot.transform,
                    new Vector3(rx, groundY + h * 0.45f, rz),
                    new Vector3(w, h, d), m);
                chunk.transform.localEulerAngles = new Vector3((i * 19f) % 45f - 22f, (i * 53f) % 360f, (i * 29f) % 40f - 20f);
            }

            bombRuinsRoot.SetActive(false);
        }

        private void CollapseStoreBuildingOnDetonation()
        {
            if (bombCollapsedSceneObjects.Count > 0) return;

            // ConvenienceStore_Map 내부에서 바닥(Floor)과 외부 도로/인도(Outdoor_View)만 남기고 건물·매대 전체를 숨겨 폐허로 교체
            GameObject mapRoot = GameObject.Find("ConvenienceStore_Map");
            if (mapRoot != null)
            {
                for (int i = 0; i < mapRoot.transform.childCount; i++)
                {
                    Transform child = mapRoot.transform.GetChild(i);
                    if (child == null || !child.gameObject.activeSelf) continue;

                    if (child.name == "Outdoor_View") continue;
                    if (child.name == "Architecture")
                    {
                        for (int a = 0; a < child.childCount; a++)
                        {
                            Transform archChild = child.GetChild(a);
                            if (archChild == null || !archChild.gameObject.activeSelf) continue;
                            if (archChild.name.IndexOf("Floor", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                            archChild.gameObject.SetActive(false);
                            bombCollapsedSceneObjects.Add(archChild.gameObject);
                        }
                        continue;
                    }

                    child.gameObject.SetActive(false);
                    bombCollapsedSceneObjects.Add(child.gameObject);
                }
            }

            // 외부 옥상 간판("24H 블랙 기업 편의점")도 폭파시켜 바닥의 부서진 간판으로 대체
            GameObject roofSignObj = ResolveRoofSignObject();
            if (roofSignObj != null && roofSignObj.activeSelf)
            {
                roofSignObj.SetActive(false);
                bombCollapsedSceneObjects.Add(roofSignObj);
            }

            // 매대 상품 오브젝트들도 함께 숨김
            GameObject sellables = GameObject.Find("Store_RealSellableItems");
            if (sellables != null && sellables.activeSelf)
            {
                sellables.SetActive(false);
                bombCollapsedSceneObjects.Add(sellables);
            }
        }

        private void RestoreCollapsedBombBuilding()
        {
            for (int i = 0; i < bombCollapsedSceneObjects.Count; i++)
            {
                if (bombCollapsedSceneObjects[i] != null)
                {
                    bombCollapsedSceneObjects[i].SetActive(true);
                }
            }
            bombCollapsedSceneObjects.Clear();
        }

        // =========================================================================
        // 3. 방화범 엔딩: 편의점 전소 화재 (BadEnding3_Arsonist)
        // =========================================================================

        private void BuildArsonFireStage()
        {
            StoreLayoutInfo layout = ResolveStoreLayout();
            float cx = layout.StoreCenterX;
            float halfW = layout.StoreWidth * 0.5f;
            float frontZ = layout.FrontZ;
            float doorX = layout.DoorX;
            float groundY = layout.SidewalkTopY;

            // 어두운 밤 + 화염 연기 안개 분위기
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.16f, 0.12f, 0.14f);
            RenderSettings.ambientEquatorColor = new Color(0.24f, 0.14f, 0.10f);
            RenderSettings.ambientGroundColor = new Color(0.10f, 0.08f, 0.08f);
            RenderSettings.ambientIntensity = 0.85f;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = new Color(0.16f, 0.10f, 0.08f);
            RenderSettings.fogDensity = 0.020f;

            endingCamera.clearFlags = CameraClearFlags.SolidColor;
            endingCamera.backgroundColor = new Color(0.06f, 0.04f, 0.05f, 1f);
            SetSceneDirectionalLights(new Vector3(28f, -150f, 0f), new Color(0.45f, 0.38f, 0.55f), 0.30f, LightShadows.None);
            DimStoreIndoorLights(0.22f);
            EnsureExteriorVisible();

            // 전소 화재 연출 중에는 멀쩡하게 빛나는 옥상 간판("24H 블랙 기업 편의점")을 숨겨 불길과 그을린 외관만 남긴다.
            GameObject arsonRoofSign = ResolveRoofSignObject();
            if (arsonRoofSign != null && arsonRoofSign.activeSelf)
            {
                arsonRoofSign.SetActive(false);
                savedEnv.HiddenSceneObjects.Add(arsonRoofSign);
            }

            // 1. PyroParticles 대형 화염 배치 (전면 유리창·출입구·내부 통로·지붕 전소·기름 불길 흔적!)
            SpawnPyroTransient(prefabWallOfFire, new Vector3(cx - halfW * 0.38f, groundY + 0.10f, frontZ + 0.05f), Vector3.zero, 1.00f);
            SpawnPyroTransient(prefabWallOfFire, new Vector3(cx + 0.7f, groundY + 0.10f, frontZ + 0.05f), Vector3.zero, 1.10f);
            SpawnPyroTransient(prefabWallOfFire, new Vector3(doorX, groundY + 0.05f, frontZ + 0.25f), Vector3.zero, 0.90f);

            SpawnPyroTransient(prefabSmallFires, new Vector3(cx - 2.4f, groundY + 0.10f, frontZ - 2.3f), Vector3.zero, 1.15f);
            SpawnPyroTransient(prefabSmallFires, new Vector3(cx + 1.2f, groundY + 0.10f, frontZ - 2.5f), Vector3.zero, 1.15f);
            SpawnPyroTransient(prefabSmallFires, new Vector3(cx - 2.8f, groundY + 3.25f, frontZ - 0.35f), Vector3.zero, 1.30f);
            SpawnPyroTransient(prefabSmallFires, new Vector3(cx + 2.6f, groundY + 3.25f, frontZ - 0.25f), Vector3.zero, 1.25f);

            SpawnPyroTransient(prefabCampFire, new Vector3(doorX - 0.55f, groundY + 0.02f, frontZ + 1.25f), Vector3.zero, 0.55f);
            SpawnPyroTransient(prefabCampFire, new Vector3(doorX - 1.35f, groundY + 0.02f, frontZ + 2.05f), Vector3.zero, 0.45f);

            // 2. 방화범(잠깐 불길을 보다가 도주!) + 버리고 간 빨간 휘발유통 + 무릎 꿇고 오열하는 사장(나)
            Shader urpLit = ResolveUrpLitShader();
            Material matGasRed = CreateRuntimeMat(urpLit, new Color(0.84f, 0.12f, 0.12f, 1f), 0.15f, 0.45f);
            Material matMetal = CreateRuntimeMat(urpLit, new Color(0.24f, 0.26f, 0.29f, 1f), 0.70f, 0.55f);
            Material matFlameGlow = CreateRuntimeMat(urpLit, new Color(1.0f, 0.38f, 0.06f, 1f), 0f, 0.6f, new Color(1.0f, 0.34f, 0.04f) * 4.2f);
            Material matHazardYellow = CreateRuntimeMat(urpLit, new Color(0.95f, 0.78f, 0.14f, 1f), 0.05f, 0.40f);

            arsonSceneElapsed = 0f;
            arsonistStartPos = new Vector3(cx - 2.1f, groundY, frontZ + 3.45f);
            arsonistEscapeDir = new Vector3(-0.82f, 0f, 0.57f).normalized;
            Vector3 arsonistRunLook = arsonistStartPos + arsonistEscapeDir * 5f;
            SpawnArsonistCharacterForEnding(stageRoot.transform, arsonistStartPos, arsonistRunLook, matMetal, matFlameGlow, urpLit, out arsonistRoot, out arsonistAnim);
            BuildRedGasolineCanister(stageRoot.transform, arsonistStartPos + new Vector3(0.85f, 0f, -0.45f), 25f, matGasRed, matMetal, matHazardYellow);

            // 불타는 편의점 앞에서 무릎 꿇고 얼굴을 감싼 채 오열하는 사장님(플레이어) — 실제 도로/인도 표면에 무릎 높이 맞춤
            Vector3 playerKneelPos = new Vector3(cx + 1.45f, groundY, frontZ + 4.30f);
            float kneelGroundY = ResolveOutdoorGroundSurfaceY(playerKneelPos, groundY);
            playerKneelPos.y = kneelGroundY;
            Vector3 playerLookStore = new Vector3(cx + 0.4f, kneelGroundY + 1.4f, frontZ);
            SpawnKneelingCryingPlayerForArson(stageRoot.transform, playerKneelPos, playerLookStore, kneelGroundY, urpLit);

            // 3. 시간이 지날수록 편의점 건물 전체가 새까맣게 그을려 타들어 가도록 머티리얼 복제 준비
            PrepareArsonBuildingCharring();

            // 4. 화염 반사 깜빡임 조명 3기
            Light l1 = CreateWorldPointLight(stageRoot.transform, "FireGlow_Center", new Vector3(cx + 0.5f, groundY + 2.4f, frontZ + 2.1f), new Color(1.0f, 0.45f, 0.12f), 20f, 8.0f);
            Light l2 = CreateWorldPointLight(stageRoot.transform, "FireGlow_Door", new Vector3(doorX, groundY + 2.1f, frontZ + 1.8f), new Color(1.0f, 0.38f, 0.08f), 16f, 7.2f);
            Light l3 = CreateWorldPointLight(stageRoot.transform, "FireGlow_Left", new Vector3(cx - 3.6f, groundY + 2.4f, frontZ + 1.7f), new Color(1.0f, 0.50f, 0.14f), 16f, 6.8f);
            arsonFlickerLights = new[] { l1, l2, l3 };

            // 5. 카메라 샷 구성 (방화범 도주 → 무릎 꿇고 오열하는 나와 검게 타들어가는 매장)
            aWideStart = new Vector3(cx - 4.8f, groundY + 2.2f, frontZ + 9.4f);
            aWideEnd = new Vector3(cx + 4.4f, groundY + 2.5f, frontZ + 9.8f);
            aWideLook = new Vector3(cx + 0.3f, groundY + 1.65f, frontZ + 0.6f);

            aPlayerCryingShotPos = playerKneelPos + new Vector3(1.55f, 1.05f, 1.95f);
            aPlayerCryingLook = new Vector3(cx + 0.55f, groundY + 0.85f, frontZ + 1.8f);

            aInteriorFirePos = new Vector3(cx + 1.6f, groundY + 1.65f, frontZ + 3.4f);
            aInteriorLook = new Vector3(cx - 1.2f, groundY + 1.3f, frontZ - 2.6f);

            endingCamera.fieldOfView = 48f;
            endingCamera.transform.position = aWideStart;
            endingCamera.transform.LookAt(aWideLook);
        }

        private void PrepareEndingBgmForActiveEnding()
        {
            endingBgmClip = null;
            endingBgmTargetGain = 0f;
            endingBgmCurrentGain = 0f;
            endingBgmFadeSeconds = 0.8f;
            endingBgmStarted = false;
            endingBgmDeferredUntilBombDetonation = false;

            string resourcePath = null;
            switch (activeEndingType)
            {
                case StoreEndingType.NormalEnding1_SuccessLowStress:
                    resourcePath = Normal1BillionaireBgmResourcePath;
                    endingBgmTargetGain = 1.00f;
                    endingBgmFadeSeconds = 0.55f;
                    break;

                case StoreEndingType.NormalEnding2_SuccessHighStress:
                    resourcePath = Normal2LonelyBgmResourcePath;
                    endingBgmTargetGain = 1.15f;
                    endingBgmFadeSeconds = 0.95f;
                    break;

                case StoreEndingType.BadEnding1_TargetShortfall:
                    resourcePath = Bad1ShortfallBgmResourcePath;
                    endingBgmTargetGain = 1.10f;
                    endingBgmFadeSeconds = 0.75f;
                    break;

                case StoreEndingType.BadEnding2_StressOverflow:
                    resourcePath = Bad2BombBgmResourcePath;
                    endingBgmTargetGain = 1.10f;
                    endingBgmFadeSeconds = 1.15f;
                    endingBgmDeferredUntilBombDetonation = true;
                    break;

                case StoreEndingType.BadEnding3_Arsonist:
                default:
                    return;
            }

            if (stageRoot == null || string.IsNullOrEmpty(resourcePath)) return;

            endingBgmClip = Resources.Load<AudioClip>(resourcePath);
            if (endingBgmClip == null) return;

            GameObject bgmObj = new GameObject("EndingBgm_AudioSource");
            bgmObj.transform.SetParent(stageRoot.transform, false);
            endingBgmAudioSource = bgmObj.AddComponent<AudioSource>();
            endingBgmAudioSource.spatialBlend = 0f;
            endingBgmAudioSource.playOnAwake = false;
            endingBgmAudioSource.loop = true;
            endingBgmAudioSource.ignoreListenerPause = true;
            endingBgmAudioSource.volume = 0f;
            endingBgmAudioSource.clip = endingBgmClip;
        }

        private void ResetEndingBgmForReplay(bool deferUntilBombDetonation)
        {
            endingBgmStarted = false;
            endingBgmCurrentGain = 0f;
            endingBgmDeferredUntilBombDetonation = deferUntilBombDetonation;
            if (endingBgmAudioSource != null)
            {
                endingBgmAudioSource.volume = 0f;
                if (endingBgmAudioSource.isPlaying)
                {
                    endingBgmAudioSource.Stop();
                }
            }
        }

        private void UpdateEndingBgm(float dt)
        {
            if (endingBgmAudioSource == null || endingBgmClip == null) return;

            if (!endingBgmStarted)
            {
                if (cinematicRevealLeadRemaining > 0f) return;
                if (endingBgmDeferredUntilBombDetonation && !bombDetonated) return;

                endingBgmAudioSource.clip = endingBgmClip;
                endingBgmAudioSource.time = 0f;
                endingBgmAudioSource.volume = 0f;
                endingBgmAudioSource.Play();
                endingBgmStarted = true;
                endingBgmCurrentGain = 0f;
            }

            float fadeRate = endingBgmTargetGain / Mathf.Max(0.15f, endingBgmFadeSeconds);
            endingBgmCurrentGain = Mathf.MoveTowards(endingBgmCurrentGain, endingBgmTargetGain, dt * fadeRate);
            float effBgm = GetEffectiveEndingBgmVolume();
            endingBgmAudioSource.volume = Mathf.Clamp01(effBgm * endingBgmCurrentGain);
            endingBgmAudioSource.mute = effBgm <= 0.0001f;
        }

        private float GetEffectiveEndingBgmVolume()
        {
            StoreAudioManager audio = FindAnyObjectByType<StoreAudioManager>();
            if (audio == null) return 0.35f;
            if (audio.VolumeState.IsBgmMuted) return 0f;
            return Mathf.Clamp01(audio.VolumeState.EffectiveBgmVolume);
        }

        private float GetEffectiveEndingSfxVolume()
        {
            StoreAudioManager audio = FindAnyObjectByType<StoreAudioManager>();
            return audio != null ? Mathf.Clamp01(audio.VolumeState.EffectiveSfxVolume) : 0.85f;
        }

        private void UpdateArsonFire(float dt)
        {
            if (cinematicRevealLeadRemaining <= 0f)
            {
                arsonSceneElapsed += dt;
            }

            for (int i = 0; i < arsonFlickerLights.Length; i++)
            {
                Light l = arsonFlickerLights[i];
                if (l == null) continue;
                float n = Mathf.PerlinNoise(Time.unscaledTime * 7.5f + i * 13.7f, i * 3.1f);
                l.intensity = 7.5f + (n - 0.5f) * 2f * 2.6f;
            }

            // 방화범: 별도 제자리 모션 없이 시작 직후부터 도로 좌측으로 전력 질주해 화면 밖으로 도주
            if (arsonistRoot != null && arsonistRoot.gameObject.activeSelf && cinematicRevealLeadRemaining <= 0f)
            {
                ShowPreferredAnimation(arsonistAnim, NpcAnimationState.Run, NpcAnimationState.Walk);
                Quaternion runRot = Quaternion.LookRotation(arsonistEscapeDir, Vector3.up);
                arsonistRoot.rotation = Quaternion.Slerp(arsonistRoot.rotation, runRot, dt * 10f);
                arsonistRoot.position += arsonistEscapeDir * (4.65f * dt);

                if (Vector3.Distance(arsonistRoot.position, arsonistStartPos) > 22f)
                {
                    arsonistRoot.gameObject.SetActive(false);
                }
            }

            // 편의점 건물 전체가 시간에 따라 점점 새까맣게 그을려 타들어감 (0~12초)
            UpdateArsonBuildingCharring(arsonSceneElapsed);

            if (autoPlayCinematic)
            {
                cinematicElapsed += dt;
                float ping = Mathf.PingPong(cinematicElapsed / 13f, 1f);
                float t = Mathf.SmoothStep(0f, 1f, ping);
                Vector3 pos = Vector3.Lerp(aWideStart, aWideEnd, t);
                pos.z += Mathf.Sin(t * Mathf.PI) * 0.7f;
                endingCamera.transform.position = pos;
                endingCamera.transform.LookAt(aWideLook);
            }
            else if (manualShotIndex > 0)
            {
                Vector3 targetPos = new Vector3(aWideLook.x, aWideLook.y + 0.85f, aWideLook.z + 9.8f);
                Vector3 targetLook = aWideLook;
                if (manualShotIndex == 2)
                {
                    targetPos = aPlayerCryingShotPos;
                    targetLook = aPlayerCryingLook;
                }
                else if (manualShotIndex == 3)
                {
                    targetPos = aInteriorFirePos;
                    targetLook = aInteriorLook;
                }

                endingCamera.transform.position = Vector3.Lerp(endingCamera.transform.position, targetPos, dt * 4f);
                Quaternion rot = Quaternion.LookRotation((targetLook - endingCamera.transform.position).normalized, Vector3.up);
                endingCamera.transform.rotation = Quaternion.Slerp(endingCamera.transform.rotation, rot, dt * 4f);
            }
        }

        private void PrepareArsonBuildingCharring()
        {
            arsonCharMaterials.Clear();
            List<Renderer> targets = new List<Renderer>();

            GameObject mapRoot = GameObject.Find("ConvenienceStore_Map");
            if (mapRoot != null)
            {
                Renderer[] mapRends = mapRoot.GetComponentsInChildren<Renderer>(includeInactive: false);
                for (int i = 0; i < mapRends.Length; i++)
                {
                    Renderer r = mapRends[i];
                    if (r == null) continue;
                    // 도로/인도는 빼고 편의점 본체·매대·외벽·지붕을 전부 그을림
                    if (IsUnderTransformNamed(r.transform, "Outdoor_View")) continue;
                    targets.Add(r);
                }
            }

            if (savedEnv.LobbyExteriorObj != null)
            {
                Transform roofSign = savedEnv.LobbyExteriorObj.transform.Find("Storefront_RoofSign");
                if (roofSign != null)
                {
                    Renderer[] signRends = roofSign.GetComponentsInChildren<Renderer>(includeInactive: false);
                    for (int i = 0; i < signRends.Length; i++)
                    {
                        if (signRends[i] != null) targets.Add(signRends[i]);
                    }
                }
            }

            Dictionary<Material, Material> clonedMap = new Dictionary<Material, Material>();
            for (int i = 0; i < targets.Count; i++)
            {
                Renderer r = targets[i];
                Material[] origMats = r.sharedMaterials;
                if (origMats == null || origMats.Length == 0) continue;

                savedEnv.ModifiedRendererMaterials.Add(new SavedRendererMaterials
                {
                    Renderer = r,
                    SharedMaterials = origMats
                });

                Material[] instMats = new Material[origMats.Length];
                for (int m = 0; m < origMats.Length; m++)
                {
                    Material src = origMats[m];
                    if (src == null) continue;

                    if (!clonedMap.TryGetValue(src, out Material clone))
                    {
                        clone = new Material(src) { name = src.name + "_ArsonCharRuntime" };
                        createdRuntimeAssets.Add(clone);
                        clonedMap[src] = clone;

                        bool usesBaseColor = clone.HasProperty("_BaseColor");
                        Color origCol = usesBaseColor
                            ? clone.GetColor("_BaseColor")
                            : (clone.HasProperty("_Color") ? clone.GetColor("_Color") : Color.white);
                        bool hasEmission = clone.HasProperty("_EmissionColor");
                        Color origEmission = hasEmission ? clone.GetColor("_EmissionColor") : Color.black;
                        bool hasSmooth = clone.HasProperty("_Smoothness");
                        float origSmooth = hasSmooth ? clone.GetFloat("_Smoothness") : 0.3f;

                        arsonCharMaterials.Add(new CharredMaterialEntry
                        {
                            Material = clone,
                            OriginalColor = origCol,
                            UsesBaseColor = usesBaseColor,
                            OriginalEmissionColor = origEmission,
                            HasEmissionColor = hasEmission,
                            OriginalSmoothness = origSmooth,
                            HasSmoothness = hasSmooth,
                            CharSpeedScale = 0.85f + (arsonCharMaterials.Count % 5) * 0.10f
                        });
                    }

                    instMats[m] = clone;
                }

                r.sharedMaterials = instMats;
            }
        }

        private void UpdateArsonBuildingCharring(float elapsed)
        {
            if (arsonCharMaterials.Count == 0) return;

            Color sootColor = new Color(0.055f, 0.045f, 0.042f, 1f);
            for (int i = 0; i < arsonCharMaterials.Count; i++)
            {
                CharredMaterialEntry entry = arsonCharMaterials[i];
                if (entry.Material == null) continue;

                float t = Mathf.Clamp01((elapsed * entry.CharSpeedScale) / 11.0f);
                float smoothT = t * t * (3f - 2f * t);

                Color c = Color.Lerp(entry.OriginalColor, sootColor, smoothT * 0.94f);
                c.a = entry.OriginalColor.a;

                if (entry.UsesBaseColor)
                {
                    entry.Material.SetColor("_BaseColor", c);
                }
                else if (entry.Material.HasProperty("_Color"))
                {
                    entry.Material.SetColor("_Color", c);
                }

                if (entry.HasEmissionColor)
                {
                    entry.Material.SetColor("_EmissionColor", Color.Lerp(entry.OriginalEmissionColor, Color.black, smoothT));
                }

                if (entry.HasSmoothness)
                {
                    entry.Material.SetFloat("_Smoothness", Mathf.Lerp(entry.OriginalSmoothness, 0.04f, smoothT));
                }
            }
        }

        private static bool IsUnderTransformNamed(Transform t, string ancestorName)
        {
            Transform cur = t;
            while (cur != null)
            {
                if (string.Equals(cur.name, ancestorName, StringComparison.Ordinal)) return true;
                cur = cur.parent;
            }
            return false;
        }

        // =========================================================================
        // Billionaire Room Props, Gold Mountains & Green Cash Towers
        // =========================================================================

        private void BuildGoldenThrone(Transform parent, string objName, Vector3 localPos, float rotY, Material matGold, Material matVelvet)
        {
            Transform throne = MakeGroup(objName, parent).transform;
            throne.localPosition = localPos;
            throne.localEulerAngles = new Vector3(0f, rotY, 0f);

            float[] lx = { -0.44f, 0.44f };
            float[] lz = { -0.38f, 0.38f };
            for (int ix = 0; ix < lx.Length; ix++)
            {
                for (int iz = 0; iz < lz.Length; iz++)
                {
                    MakeCyl("Leg", throne, new Vector3(lx[ix], 0.19f, lz[iz]), new Vector3(0.075f, 0.19f, 0.075f), matGold);
                    MakeSphere("Foot", throne, new Vector3(lx[ix], 0.045f, lz[iz]), new Vector3(0.11f, 0.09f, 0.11f), matGold);
                }
            }

            MakeBox("SeatFrame_Gold", throne, new Vector3(0f, 0.36f, 0f), new Vector3(1.04f, 0.10f, 0.88f), matGold);
            MakeBox("SeatCushion_Velvet", throne, new Vector3(0f, 0.44f, 0.02f), new Vector3(0.90f, 0.11f, 0.78f), matVelvet);

            MakeBox("BackFrame_Gold", throne, new Vector3(0f, 1.14f, -0.41f), new Vector3(1.04f, 1.42f, 0.11f), matGold);
            MakeBox("BackCushion_Velvet", throne, new Vector3(0f, 1.11f, -0.34f), new Vector3(0.84f, 1.18f, 0.09f), matVelvet);
            MakeCyl("BackPillar_L", throne, new Vector3(-0.51f, 1.20f, -0.40f), new Vector3(0.09f, 0.80f, 0.09f), matGold);
            MakeCyl("BackPillar_R", throne, new Vector3(0.51f, 1.20f, -0.40f), new Vector3(0.09f, 0.80f, 0.09f), matGold);
            MakeSphere("Finial_L", throne, new Vector3(-0.51f, 2.02f, -0.40f), new Vector3(0.14f, 0.14f, 0.14f), matGold);
            MakeSphere("Finial_R", throne, new Vector3(0.51f, 2.02f, -0.40f), new Vector3(0.14f, 0.14f, 0.14f), matGold);

            MakeBox("CrownBase", throne, new Vector3(0f, 1.90f, -0.41f), new Vector3(0.82f, 0.12f, 0.12f), matGold);
            MakeSphere("CrownJewel_Center", throne, new Vector3(0f, 2.10f, -0.41f), new Vector3(0.24f, 0.24f, 0.12f), matGold);
            MakeSphere("CrownRuby", throne, new Vector3(0f, 2.10f, -0.35f), new Vector3(0.10f, 0.10f, 0.06f), matVelvet);
            MakeSphere("CrownTip_L", throne, new Vector3(-0.26f, 2.02f, -0.41f), new Vector3(0.15f, 0.15f, 0.10f), matGold);
            MakeSphere("CrownTip_R", throne, new Vector3(0.26f, 2.02f, -0.41f), new Vector3(0.15f, 0.15f, 0.10f), matGold);

            for (int s = 0; s < 2; s++)
            {
                float side = s == 0 ? -1f : 1f;
                MakeBox("Armrest_Gold_" + s, throne, new Vector3(side * 0.51f, 0.70f, 0.02f), new Vector3(0.11f, 0.09f, 0.82f), matGold);
                MakeBox("Armrest_Pad_" + s, throne, new Vector3(side * 0.51f, 0.75f, 0.02f), new Vector3(0.085f, 0.04f, 0.68f), matVelvet);
                MakeCyl("ArmSupport_" + s, throne, new Vector3(side * 0.51f, 0.54f, 0.35f), new Vector3(0.07f, 0.16f, 0.07f), matGold);
                MakeSphere("ArmFrontBall_" + s, throne, new Vector3(side * 0.51f, 0.71f, 0.43f), new Vector3(0.11f, 0.11f, 0.11f), matGold);
            }
        }

        private void BuildCelebrationTable(Transform parent, Vector3 localPos, Material matGold, Material matMarbleWhite)
        {
            Transform table = MakeGroup("LuxurySideTable", parent).transform;
            table.localPosition = localPos;

            MakeCyl("TableBase_Gold", table, new Vector3(0f, 0.03f, 0f), new Vector3(0.46f, 0.03f, 0.46f), matGold);
            MakeCyl("TablePillar_Gold", table, new Vector3(0f, 0.33f, 0f), new Vector3(0.08f, 0.30f, 0.08f), matGold);
            MakeCyl("TableTop_GoldRim", table, new Vector3(0f, 0.64f, 0f), new Vector3(0.76f, 0.03f, 0.76f), matGold);
            MakeCyl("TableTop_Marble", table, new Vector3(0f, 0.655f, 0f), new Vector3(0.71f, 0.025f, 0.71f), matMarbleWhite);

            float[] gobletX = { -0.18f, 0.18f };
            for (int i = 0; i < gobletX.Length; i++)
            {
                Transform cup = MakeGroup("GoldenGoblet_" + i, table).transform;
                cup.localPosition = new Vector3(gobletX[i], 0.68f, 0.08f);
                MakeCyl("Foot", cup, new Vector3(0f, 0.01f, 0f), new Vector3(0.07f, 0.01f, 0.07f), matGold);
                MakeCyl("Stem", cup, new Vector3(0f, 0.06f, 0f), new Vector3(0.018f, 0.05f, 0.018f), matGold);
                MakeCyl("Bowl", cup, new Vector3(0f, 0.14f, 0f), new Vector3(0.08f, 0.05f, 0.08f), matGold);
            }

            // 씬의 실제 Cake 매대 상품이 있으면 테이블 위에 축하 케이크로 복제 배치
            GameObject cakeTemplate = FindSceneCakeTemplate();
            if (cakeTemplate != null)
            {
                Vector3 cakeWorldPos = table.TransformPoint(new Vector3(0f, 0.675f, -0.10f));
                SpawnNormalizedModel(cakeTemplate, table, cakeWorldPos, 0f, 0.22f, false, out _, null);
            }
        }

        private void BuildGoldMountains(Transform roomRoot, float daisTopY, Material fallbackGoldMat, bool keepRightDaisClear = false)
        {
            Transform goldGroup = MakeGroup("04_GoldMountains", roomRoot).transform;
            GameObject goldStackPrefab = Resources.Load<GameObject>(GoldIgnotsResourcePath);
            GameObject singleIngotPrefab = Resources.Load<GameObject>(SingleIngotResourcePath);
            GameObject medievalCoinsPrefab = Resources.Load<GameObject>(MedievalCoinsResourcePath);
            GameObject devtoidCoinsPrefab = Resources.Load<GameObject>(DevtoidCoinsResourcePath);

            Material coinGoldMat = Resources.Load<Material>(GoldCoinsMatResourcePath);
            if (coinGoldMat == null) coinGoldMat = fallbackGoldMat;

            Vector3[] leftBaseStacks =
            {
                new Vector3(-3.35f, 0f,  2.55f), new Vector3(-4.50f, 0f,  2.55f),
                new Vector3(-3.30f, 0f,  1.35f), new Vector3(-4.45f, 0f,  1.35f),
                new Vector3(-3.40f, 0f,  0.15f), new Vector3(-4.55f, 0f,  0.15f),
                new Vector3(-3.65f, 0f, -1.05f), new Vector3(-4.75f, 0f, -1.05f)
            };

            float measuredStackH = 0.45f;
            for (int i = 0; i < leftBaseStacks.Length; i++)
            {
                SpawnGoldStackOrFallback(goldStackPrefab, goldGroup, roomRoot.TransformPoint(leftBaseStacks[i]),
                    i % 2 == 0 ? 5f : -6f, 1.25f, coinGoldMat, out float h);
                if (i == 0 && h > 0.05f) measuredStackH = h;
            }

            float layerY1 = measuredStackH * 0.96f;
            float layerY2 = measuredStackH * 1.92f;

            SpawnGoldStackOrFallback(goldStackPrefab, goldGroup, roomRoot.TransformPoint(new Vector3(-3.92f, layerY1, 2.50f)), 4f, 1.18f, coinGoldMat, out _);
            SpawnGoldStackOrFallback(goldStackPrefab, goldGroup, roomRoot.TransformPoint(new Vector3(-3.88f, layerY1, 1.35f)), -5f, 1.18f, coinGoldMat, out _);
            SpawnGoldStackOrFallback(goldStackPrefab, goldGroup, roomRoot.TransformPoint(new Vector3(-3.98f, layerY1, 0.15f)), 6f, 1.15f, coinGoldMat, out _);
            SpawnGoldStackOrFallback(goldStackPrefab, goldGroup, roomRoot.TransformPoint(new Vector3(-4.20f, layerY1, -1.05f)), -4f, 1.08f, coinGoldMat, out _);
            SpawnGoldStackOrFallback(goldStackPrefab, goldGroup, roomRoot.TransformPoint(new Vector3(-3.90f, layerY2, 1.92f)), 8f, 1.05f, coinGoldMat, out _);
            SpawnGoldStackOrFallback(goldStackPrefab, goldGroup, roomRoot.TransformPoint(new Vector3(-3.95f, layerY2, 0.75f)), -7f, 1.02f, coinGoldMat, out _);

            Vector3[] rightBaseStacks =
            {
                new Vector3( 3.35f, 0f,  2.55f), new Vector3( 4.50f, 0f,  2.55f),
                new Vector3( 3.30f, 0f,  1.35f), new Vector3( 4.45f, 0f,  1.35f),
                new Vector3( 3.40f, 0f,  0.15f), new Vector3( 4.55f, 0f,  0.15f),
                new Vector3( 3.65f, 0f, -1.05f), new Vector3( 4.75f, 0f, -1.05f)
            };
            for (int i = 0; i < rightBaseStacks.Length; i++)
            {
                SpawnGoldStackOrFallback(goldStackPrefab, goldGroup, roomRoot.TransformPoint(rightBaseStacks[i]),
                    i % 2 == 0 ? -5f : 6f, 1.25f, coinGoldMat, out _);
            }

            SpawnGoldStackOrFallback(goldStackPrefab, goldGroup, roomRoot.TransformPoint(new Vector3(3.92f, layerY1, 2.50f)), -4f, 1.18f, coinGoldMat, out _);
            SpawnGoldStackOrFallback(goldStackPrefab, goldGroup, roomRoot.TransformPoint(new Vector3(3.88f, layerY1, 1.35f)), 5f, 1.18f, coinGoldMat, out _);
            SpawnGoldStackOrFallback(goldStackPrefab, goldGroup, roomRoot.TransformPoint(new Vector3(3.98f, layerY1, 0.15f)), -6f, 1.15f, coinGoldMat, out _);
            SpawnGoldStackOrFallback(goldStackPrefab, goldGroup, roomRoot.TransformPoint(new Vector3(4.20f, layerY1, -1.05f)), 4f, 1.08f, coinGoldMat, out _);
            SpawnGoldStackOrFallback(goldStackPrefab, goldGroup, roomRoot.TransformPoint(new Vector3(3.90f, layerY2, 1.92f)), -8f, 1.05f, coinGoldMat, out _);
            SpawnGoldStackOrFallback(goldStackPrefab, goldGroup, roomRoot.TransformPoint(new Vector3(3.95f, layerY2, 0.75f)), 7f, 1.02f, coinGoldMat, out _);

            // 단상 뒤/앞 금괴 더미
            SpawnGoldStackOrFallback(goldStackPrefab, goldGroup, roomRoot.TransformPoint(new Vector3(-2.65f, 0f, 3.65f)), 4f, 1.22f, coinGoldMat, out _);
            SpawnGoldStackOrFallback(goldStackPrefab, goldGroup, roomRoot.TransformPoint(new Vector3( 2.65f, 0f, 3.65f)), -6f, 1.22f, coinGoldMat, out _);
            SpawnGoldStackOrFallback(goldStackPrefab, goldGroup, roomRoot.TransformPoint(new Vector3(-2.65f, layerY1, 3.65f)), -12f, 1.10f, coinGoldMat, out _);
            SpawnGoldStackOrFallback(goldStackPrefab, goldGroup, roomRoot.TransformPoint(new Vector3( 2.65f, layerY1, 3.65f)), 14f, 1.10f, coinGoldMat, out _);
            SpawnGoldStackOrFallback(goldStackPrefab, goldGroup, roomRoot.TransformPoint(new Vector3(-2.35f, 0f, -0.65f)), 32f, 0.85f, coinGoldMat, out _);
            SpawnGoldStackOrFallback(goldStackPrefab, goldGroup, roomRoot.TransformPoint(new Vector3( 2.35f, 0f, -0.65f)), -28f, 0.85f, coinGoldMat, out _);
            SpawnGoldStackOrFallback(goldStackPrefab, goldGroup, roomRoot.TransformPoint(new Vector3(-1.82f, daisTopY, 2.35f)), 18f, 0.62f, coinGoldMat, out _);
            SpawnGoldStackOrFallback(goldStackPrefab, goldGroup, roomRoot.TransformPoint(new Vector3( 1.82f, daisTopY, 2.35f)), -22f, 0.62f, coinGoldMat, out _);

            // 흩뿌려진 낱개 금괴
            Vector3[] scatteredIngots =
            {
                new Vector3(-1.55f, 0.02f, -0.85f), new Vector3(-1.20f, 0.02f, -1.25f),
                new Vector3(-1.85f, 0.02f, -1.95f), new Vector3(-2.15f, 0.02f, -2.55f),
                new Vector3( 1.55f, 0.02f, -0.85f), new Vector3( 1.25f, 0.02f, -1.35f),
                new Vector3( 1.90f, 0.02f, -2.05f), new Vector3( 2.25f, 0.02f, -2.60f),
                new Vector3(-0.75f, 0.02f, -2.15f), new Vector3( 0.85f, 0.02f, -2.35f),
                new Vector3(-0.22f, daisTopY + 0.68f, 1.20f), new Vector3(0.24f, daisTopY + 0.68f, 1.18f)
            };
            for (int i = 0; i < scatteredIngots.Length; i++)
            {
                if (keepRightDaisClear && scatteredIngots[i].y > daisTopY + 0.30f)
                {
                    continue;
                }
                Vector3 wp = roomRoot.TransformPoint(scatteredIngots[i]);
                if (singleIngotPrefab != null)
                {
                    SpawnNormalizedModel(singleIngotPrefab, goldGroup, wp, i * 47f + 15f, 0.30f, true, out _, coinGoldMat);
                }
                else
                {
                    GameObject bar = MakeBox("FallbackIngot_" + i, goldGroup, scatteredIngots[i] + Vector3.up * 0.04f, new Vector3(0.26f, 0.08f, 0.12f), coinGoldMat);
                    bar.transform.localEulerAngles = new Vector3(0f, i * 47f + 15f, 0f);
                }
            }

            // 금화 더미
            Vector3[] coinPiles =
            {
                new Vector3(-2.35f, 0f,  0.45f), new Vector3( 2.35f, 0f,  0.45f),
                new Vector3(-2.70f, 0f, -1.50f), new Vector3( 2.70f, 0f, -1.50f),
                new Vector3(-1.55f, 0f, -2.85f), new Vector3( 1.55f, 0f, -2.85f),
                new Vector3(-3.05f, 0f, -2.65f), new Vector3( 3.05f, 0f, -2.65f),
                new Vector3(-0.85f, 0.17f, 0.10f), new Vector3( 0.85f, 0.17f, 0.10f),
                new Vector3( 0.00f, 0.02f, -0.55f)
            };
            for (int i = 0; i < coinPiles.Length; i++)
            {
                GameObject coinAsset = (i % 2 == 0) ? (devtoidCoinsPrefab ?? medievalCoinsPrefab) : (medievalCoinsPrefab ?? devtoidCoinsPrefab);
                float size = i >= 8 ? 0.55f : 0.88f;
                Vector3 wp = roomRoot.TransformPoint(coinPiles[i]);
                if (coinAsset != null)
                {
                    SpawnNormalizedModel(coinAsset, goldGroup, wp, i * 53f, size, coinAsset == medievalCoinsPrefab, out _, coinGoldMat);
                }
                else
                {
                    MakeCyl("FallbackCoins_" + i, goldGroup, coinPiles[i] + Vector3.up * 0.06f, new Vector3(size * 0.6f, 0.06f, size * 0.6f), coinGoldMat);
                }
            }
        }

        private void SpawnGoldStackOrFallback(GameObject prefab, Transform parent, Vector3 worldPos, float rotY, float targetWidth, Material goldMat, out float finalHeight)
        {
            if (prefab != null)
            {
                SpawnNormalizedModel(prefab, parent, worldPos, rotY, targetWidth, true, out finalHeight, goldMat);
                return;
            }

            finalHeight = 0.42f;
            GameObject box = MakeBox("FallbackGoldStack", parent, parent.InverseTransformPoint(worldPos) + Vector3.up * 0.21f, new Vector3(targetWidth, 0.42f, targetWidth * 0.72f), goldMat);
            box.transform.localEulerAngles = new Vector3(0f, rotY, 0f);
        }

        private void BuildGreenCashTowers(Transform roomRoot, float daisTopY, Shader urpLit, bool keepRightDaisClear = false)
        {
            Texture2D billTopTex = CreateProceduralGreenBillTopTexture();
            Texture2D billSideTex = CreateProceduralGreenBillSideTexture();

            Material matTop = CreateRuntimeMat(urpLit, Color.white, 0f, 0.18f);
            matTop.SetTexture("_BaseMap", billTopTex);
            matTop.SetTextureScale("_BaseMap", new Vector2(2f, 2f));

            Material matSingleTop = CreateRuntimeMat(urpLit, Color.white, 0f, 0.18f);
            matSingleTop.SetTexture("_BaseMap", billTopTex);
            matSingleTop.SetTextureScale("_BaseMap", Vector2.one);

            Material matSide = CreateRuntimeMat(urpLit, Color.white, 0f, 0.15f);
            matSide.SetTexture("_BaseMap", billSideTex);
            matSide.SetTextureScale("_BaseMap", new Vector2(2f, 3f));

            Material matStrap = CreateRuntimeMat(urpLit, new Color(0.97f, 0.93f, 0.76f, 1f), 0f, 0.25f);

            Transform cashGroup = MakeGroup("05_GreenCashTowers", roomRoot).transform;

            BuildCashTower(cashGroup, "CashTower_BackFarLeft",   new Vector3(-5.05f, 0f, 4.15f), 1.30f, 0.86f, 3.35f,   4f, matTop, matSingleTop, matSide, matStrap);
            BuildCashTower(cashGroup, "CashTower_BackMidLeft",   new Vector3(-3.75f, 0f, 4.32f), 1.25f, 0.80f, 2.80f,  -4f, matTop, matSingleTop, matSide, matStrap);
            BuildCashTower(cashGroup, "CashTower_BackInnerLeft", new Vector3(-2.45f, 0f, 4.35f), 1.15f, 0.76f, 2.30f,   5f, matTop, matSingleTop, matSide, matStrap);
            BuildCashTower(cashGroup, "CashTower_SideLeftBack",  new Vector3(-5.30f, 0f, 2.75f), 1.00f, 0.90f, 2.60f,  87f, matTop, matSingleTop, matSide, matStrap);
            BuildCashTower(cashGroup, "CashTower_SideLeftMid",   new Vector3(-5.35f, 0f, 1.40f), 0.95f, 0.86f, 2.15f,  93f, matTop, matSingleTop, matSide, matStrap);

            BuildCashTower(cashGroup, "CashTower_BackFarRight",   new Vector3( 5.05f, 0f, 4.15f), 1.30f, 0.86f, 3.40f,  -5f, matTop, matSingleTop, matSide, matStrap);
            BuildCashTower(cashGroup, "CashTower_BackMidRight",   new Vector3( 3.75f, 0f, 4.32f), 1.25f, 0.80f, 2.85f,   4f, matTop, matSingleTop, matSide, matStrap);
            BuildCashTower(cashGroup, "CashTower_BackInnerRight", new Vector3( 2.45f, 0f, 4.35f), 1.15f, 0.76f, 2.25f,  -6f, matTop, matSingleTop, matSide, matStrap);
            BuildCashTower(cashGroup, "CashTower_SideRightBack",  new Vector3( 5.30f, 0f, 2.75f), 1.00f, 0.90f, 2.65f, -86f, matTop, matSingleTop, matSide, matStrap);
            BuildCashTower(cashGroup, "CashTower_SideRightMid",   new Vector3( 5.35f, 0f, 1.40f), 0.95f, 0.86f, 2.20f, -92f, matTop, matSingleTop, matSide, matStrap);

            BuildCashTower(cashGroup, "CashTower_CenterLeft",  new Vector3(-1.12f, 0f, 4.38f), 1.08f, 0.72f, 1.95f,  3f, matTop, matSingleTop, matSide, matStrap);
            BuildCashTower(cashGroup, "CashTower_CenterMid",   new Vector3( 0.00f, 0f, 4.40f), 1.04f, 0.70f, 1.75f, -2f, matTop, matSingleTop, matSide, matStrap);
            BuildCashTower(cashGroup, "CashTower_CenterRight", new Vector3( 1.12f, 0f, 4.38f), 1.08f, 0.72f, 2.00f, -3f, matTop, matSingleTop, matSide, matStrap);

            Vector3[] scatteredBundles =
            {
                new Vector3(-1.75f, daisTopY, 0.75f), new Vector3(-1.92f, daisTopY, 0.92f),
                new Vector3( 1.75f, daisTopY, 0.75f), new Vector3( 1.90f, daisTopY, 0.95f),
                new Vector3(-0.48f, daisTopY, 0.70f), new Vector3( 0.52f, daisTopY, 0.72f),
                new Vector3(-1.62f, 0.02f, -1.60f),   new Vector3(-1.42f, 0.02f, -1.78f),
                new Vector3( 1.62f, 0.02f, -1.55f),   new Vector3( 1.45f, 0.02f, -1.82f),
                new Vector3(-0.95f, 0.02f, -2.65f),   new Vector3( 1.02f, 0.02f, -2.55f),
                new Vector3(-0.22f, daisTopY + 0.67f, 1.40f)
            };
            for (int i = 0; i < scatteredBundles.Length; i++)
            {
                if (keepRightDaisClear &&
                    ((scatteredBundles[i].x > 0.10f && scatteredBundles[i].y >= daisTopY - 0.02f) ||
                     scatteredBundles[i].y > daisTopY + 0.30f))
                {
                    continue;
                }
                CreateCashBundle(cashGroup, "CashBundle_Loose_" + i, scatteredBundles[i], i * 37f + 12f, 1.15f, matSingleTop, matSide, matStrap);
                if (i % 3 == 0)
                {
                    CreateCashBundle(cashGroup, "CashBundle_Stack_" + i, scatteredBundles[i] + new Vector3(0.03f, 0.068f, -0.02f), i * 51f + 25f, 1.12f, matSingleTop, matSide, matStrap);
                }
            }
        }

        private static void BuildCashTower(Transform parent, string name, Vector3 localPos, float width, float depth, float totalHeight, float baseRotY, Material matTop, Material matSingleTop, Material matSide, Material matStrap)
        {
            Transform tower = MakeGroup(name, parent).transform;
            tower.localPosition = localPos;
            tower.localEulerAngles = new Vector3(0f, baseRotY, 0f);

            int layers = Mathf.Max(3, Mathf.RoundToInt(totalHeight / 0.34f));
            float layerH = totalHeight / layers;

            for (int i = 0; i < layers; i++)
            {
                float taper = Mathf.Lerp(1.0f, 0.80f, i / (float)Mathf.Max(1, layers - 1));
                float w = width * taper;
                float d = depth * taper;
                float yCenter = i * layerH + layerH * 0.5f;
                float jitterRot = (i % 2 == 0 ? 1f : -1f) * (2.5f + (i % 3) * 1.4f);
                float jitterX = ((i % 3) - 1) * 0.025f;

                Transform tier = MakeGroup("Tier_" + i, tower).transform;
                tier.localPosition = new Vector3(jitterX, yCenter, 0f);
                tier.localEulerAngles = new Vector3(0f, jitterRot, 0f);

                MakeBox("CashBlock_Side", tier, Vector3.zero, new Vector3(w, layerH * 0.96f, d), matSide);
                MakeBox("CashBlock_Top", tier, new Vector3(0f, layerH * 0.485f, 0f), new Vector3(w * 0.99f, 0.012f, d * 0.99f), matTop);
                MakeBox("Strap_L", tier, new Vector3(-w * 0.24f, 0f, 0f), new Vector3(0.08f, layerH * 0.975f, d * 1.015f), matStrap);
                MakeBox("Strap_R", tier, new Vector3( w * 0.24f, 0f, 0f), new Vector3(0.08f, layerH * 0.975f, d * 1.015f), matStrap);
            }

            CreateCashBundle(tower, "TopBundle_1", new Vector3(-width * 0.18f, totalHeight, -depth * 0.10f), 18f, 1.35f, matSingleTop, matSide, matStrap);
            CreateCashBundle(tower, "TopBundle_2", new Vector3( width * 0.16f, totalHeight,  depth * 0.08f), -26f, 1.35f, matSingleTop, matSide, matStrap);
            CreateCashBundle(tower, "TopBundle_3", new Vector3( 0.02f, totalHeight + 0.075f, 0.00f), 42f, 1.30f, matSingleTop, matSide, matStrap);
        }

        private static void CreateCashBundle(Transform parent, string name, Vector3 localPos, float rotY, float scale, Material matTop, Material matSide, Material matStrap)
        {
            Transform b = MakeGroup(name, parent).transform;
            b.localPosition = localPos;
            b.localEulerAngles = new Vector3(0f, rotY, 0f);

            float w = 0.24f * scale;
            float h = 0.068f * scale;
            float d = 0.115f * scale;
            MakeBox("Side", b, new Vector3(0f, h * 0.5f, 0f), new Vector3(w, h, d), matSide);
            MakeBox("Top", b, new Vector3(0f, h + 0.002f, 0f), new Vector3(w * 0.99f, 0.006f, d * 0.99f), matTop);
            MakeBox("Band", b, new Vector3(0f, h * 0.5f + 0.001f, 0f), new Vector3(w * 0.22f, h * 1.06f, d * 1.04f), matStrap);
        }

        // =========================================================================
        // Real Store Character Spawners (with Stylized Fallbacks)
        // =========================================================================

        private static void ShowPreferredAnimation(
            NpcCharacterAnimation anim,
            NpcAnimationState primary,
            NpcAnimationState fallback,
            Vector3? target = null,
            float progress = 0f)
        {
            if (anim == null) return;
            if (anim.CanShow(primary))
            {
                anim.Show(primary, target, progress);
            }
            else if (anim.CanShow(fallback))
            {
                anim.Show(fallback, target, progress);
            }
            else
            {
                anim.Show(NpcAnimationState.Idle);
            }
        }

        private void UpdateBillionairePerformances(float dt)
        {
            // 4구간 반복 사이클 (각 3.8초 = 총 15.2초):
            // 0: 머니건 쏘기 → 1: 댄스 1 (Standing_Dancing) → 2: 머니건 쏘기 → 3: 댄스 2 (양손 하이파이브/루프펌프 파티 댄스)
            const float segmentSeconds = 3.8f;
            int step = Mathf.FloorToInt(Mathf.Repeat(billionaireAnimElapsed, segmentSeconds * 4f) / segmentSeconds);
            int mode = step == 1 ? 1 : (step == 3 ? 2 : 0);
            billionaireActivePerformanceMode = mode;

            for (int i = 0; i < billionairePerformers.Count; i++)
            {
                BillionairePerformer p = billionairePerformers[i];
                if (p == null || p.Root == null) continue;

                float t = billionaireAnimElapsed + p.GrooveOffset;
                bool showGun = mode == 0;
                if (p.MoneyGunObj != null && p.MoneyGunObj.activeSelf != showGun)
                {
                    p.MoneyGunObj.SetActive(showGun);
                }

                if (mode == 0)
                {
                    // 머니건 쏘기: 좌우·상향으로 스윕하며 화려하게 지폐 발사
                    if (p.Animator != null) p.Animator.speed = 1f;
                    float sway = Mathf.Sin(t * 2.4f);
                    float bob = Mathf.Abs(Mathf.Sin(t * 4.8f)) * 0.025f;
                    Vector3 fwd = p.BaseWorldRot * Vector3.forward;
                    Vector3 right = p.BaseWorldRot * Vector3.right;
                    p.Root.position = p.BaseWorldPos + right * (sway * 0.06f) + Vector3.up * bob;
                    p.Root.rotation = p.BaseWorldRot * Quaternion.Euler(0f, sway * 16f, 0f);

                    Vector3 aimTarget = p.Root.position + fwd * 1.95f +
                                        Vector3.up * (1.58f + Mathf.Sin(t * 4.2f) * 0.22f) +
                                        right * (sway * 0.65f);
                    if (p.Anim != null)
                    {
                        if (p.Anim.CanShow(NpcAnimationState.Point))
                        {
                            p.Anim.Show(NpcAnimationState.Point, aimTarget, 1f);
                        }
                        else
                        {
                            ShowPreferredAnimation(p.Anim, NpcAnimationState.Celebrate, NpcAnimationState.Idle);
                        }
                    }

                    if (billionaireAnimElapsed >= p.NextBillEmitTime && p.MoneyGunMuzzle != null)
                    {
                        p.NextBillEmitTime = billionaireAnimElapsed + 0.065f;
                        EmitBillionaireMoneyBill(p.MoneyGunMuzzle);
                    }
                }
                else if (mode == 1)
                {
                    // 댄스 1: PolyPerfect 네이티브 클럽 그루브 댄스 (Standing_Dancing)
                    if (p.Animator != null) p.Animator.speed = 1.08f;
                    p.Root.position = Vector3.Lerp(p.Root.position, p.BaseWorldPos, dt * 8f);
                    p.Root.rotation = Quaternion.Slerp(p.Root.rotation, p.BaseWorldRot, dt * 8f);
                    ShowPreferredAnimation(p.Anim, NpcAnimationState.Celebrate, NpcAnimationState.Confetti);
                }
                else
                {
                    // 댄스 2: 에너지 넘치는 양손 업 파티 바운스 댄스 (Confetti + LateUpdate 리듬 스텝/암펌프/바운스)
                    if (p.Animator != null) p.Animator.speed = 1.0f;
                    float beat = t * 6.8f; // ~130 BPM
                    float sideStep = Mathf.Sin(beat * 0.5f) * 0.16f;
                    float hop = Mathf.Pow(Mathf.Max(0f, Mathf.Sin(beat)), 1.6f) * 0.085f;
                    float yawGroove = Mathf.Sin(beat * 0.5f) * 18f;
                    Vector3 right = p.BaseWorldRot * Vector3.right;
                    p.Root.position = p.BaseWorldPos + right * sideStep + Vector3.up * hop;
                    p.Root.rotation = p.BaseWorldRot * Quaternion.Euler(0f, yawGroove, 0f);

                    if (p.Anim != null)
                    {
                        if (p.Anim.CanShow(NpcAnimationState.Confetti))
                        {
                            p.Anim.Show(NpcAnimationState.Confetti, progress: 0.5f);
                        }
                        else
                        {
                            ShowPreferredAnimation(p.Anim, NpcAnimationState.Celebrate, NpcAnimationState.Idle);
                        }
                    }
                }
            }
        }

        private void ApplyBillionaireDance2LateUpdatePose()
        {
            if (billionaireActivePerformanceMode != 2) return;

            for (int i = 0; i < billionairePerformers.Count; i++)
            {
                BillionairePerformer p = billionairePerformers[i];
                if (p == null || p.Animator == null || !p.Animator.isHuman) continue;

                float t = billionaireAnimElapsed + p.GrooveOffset;
                float beat = t * 6.8f;

                // 리드미컬한 상체 좌우 흔들기 + 헤드 바운스 + 양팔 번갈아 루프 펌프
                Transform spine = p.Animator.GetBoneTransform(HumanBodyBones.Spine);
                Transform chest = p.Animator.GetBoneTransform(HumanBodyBones.Chest);
                Transform head = p.Animator.GetBoneTransform(HumanBodyBones.Head);
                Transform rUpperArm = p.Animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
                Transform lUpperArm = p.Animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                Transform rLowerArm = p.Animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
                Transform lLowerArm = p.Animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);

                float lean = Mathf.Sin(beat * 0.5f) * 11f;
                float twist = Mathf.Cos(beat * 0.5f) * 14f;
                if (spine != null) spine.localRotation *= Quaternion.Euler(Mathf.Sin(beat) * 6f, twist * 0.5f, lean * 0.6f);
                if (chest != null) chest.localRotation *= Quaternion.Euler(Mathf.Sin(beat) * 5f, twist * 0.5f, lean * 0.4f);
                if (head != null) head.localRotation *= Quaternion.Euler(Mathf.Sin(beat * 2f) * 8f, -twist * 0.35f, -lean * 0.3f);

                // 양팔 번갈아 하늘로 펌핑(Raise-the-Roof / Victory Pump)
                float pumpR = Mathf.Sin(beat) * 26f;
                float pumpL = Mathf.Sin(beat + Mathf.PI) * 26f;
                if (rUpperArm != null) rUpperArm.localRotation *= Quaternion.Euler(0f, 0f, pumpR);
                if (lUpperArm != null) lUpperArm.localRotation *= Quaternion.Euler(0f, 0f, -pumpL);
                if (rLowerArm != null) rLowerArm.localRotation *= Quaternion.Euler(Mathf.Abs(Mathf.Sin(beat)) * 22f, 0f, 0f);
                if (lLowerArm != null) lLowerArm.localRotation *= Quaternion.Euler(Mathf.Abs(Mathf.Sin(beat + Mathf.PI)) * 22f, 0f, 0f);
            }
        }

        private void BuildBillionaireMoneyBillPool(Transform roomRoot, Material billMat)
        {
            Transform poolRoot = MakeGroup("05B_FlyingMoneyBills", roomRoot).transform;
            const int poolCount = 72;
            for (int i = 0; i < poolCount; i++)
            {
                GameObject bill = MakeBox($"FlyingBill_{i}", poolRoot, Vector3.zero, new Vector3(0.155f, 0.0028f, 0.072f), billMat);
                bill.SetActive(false);
                billionaireMoneyBills.Add(new FlyingMoneyBill
                {
                    Transform = bill.transform,
                    Active = false
                });
            }
        }

        private void EmitBillionaireMoneyBill(Transform muzzle)
        {
            if (billionaireMoneyBills.Count == 0 || muzzle == null) return;

            FlyingMoneyBill bill = billionaireMoneyBills[billionaireNextBillPoolIdx];
            billionaireNextBillPoolIdx = (billionaireNextBillPoolIdx + 1) % billionaireMoneyBills.Count;
            if (bill.Transform == null) return;

            Vector3 dir = (muzzle.forward + Vector3.up * Random.Range(0.28f, 0.72f) +
                           muzzle.right * Random.Range(-0.42f, 0.42f)).normalized;
            float speed = Random.Range(2.25f, 3.75f);

            bill.Transform.position = muzzle.position + muzzle.forward * 0.05f;
            bill.Transform.rotation = Quaternion.LookRotation(dir, Vector3.up) *
                                      Quaternion.Euler(Random.Range(-35f, 35f), Random.Range(0f, 360f), Random.Range(-35f, 35f));
            bill.Transform.gameObject.SetActive(true);
            bill.Velocity = dir * speed;
            bill.SpinEuler = new Vector3(
                Random.Range(-290f, 290f),
                Random.Range(-240f, 240f),
                Random.Range(-320f, 320f));
            bill.Age = 0f;
            bill.Lifetime = Random.Range(3.2f, 4.4f);
            bill.FlutterSeed = Random.Range(0f, 10f);
            bill.Active = true;
        }

        private void UpdateBillionaireFlyingBills(float dt)
        {
            float floorY = BillionaireRoomOrigin.y + 0.024f;
            for (int i = 0; i < billionaireMoneyBills.Count; i++)
            {
                FlyingMoneyBill bill = billionaireMoneyBills[i];
                if (!bill.Active || bill.Transform == null) continue;

                bill.Age += dt;
                if (bill.Age >= bill.Lifetime)
                {
                    bill.Active = false;
                    bill.Transform.gameObject.SetActive(false);
                    continue;
                }

                Vector3 pos = bill.Transform.position;
                if (pos.y > floorY)
                {
                    // 공기 저항으로 빠르게 감속한 뒤 지폐 특유의 좌우 팔랑거림으로 천천히 낙하
                    float drag = Mathf.Exp(-2.35f * dt);
                    bill.Velocity.x *= drag;
                    bill.Velocity.z *= drag;
                    bill.Velocity.y = Mathf.Max(-0.85f, bill.Velocity.y - 2.65f * dt);

                    float flutter = Mathf.Sin(bill.Age * 7.5f + bill.FlutterSeed);
                    Vector3 drift = new Vector3(flutter * 0.55f, 0f, Mathf.Cos(bill.Age * 5.8f + bill.FlutterSeed) * 0.42f);
                    pos += (bill.Velocity + drift) * dt;
                    if (pos.y <= floorY)
                    {
                        pos.y = floorY;
                        bill.Velocity = Vector3.zero;
                        Vector3 e = bill.Transform.eulerAngles;
                        bill.Transform.eulerAngles = new Vector3(0f, e.y, 0f);
                    }
                    else
                    {
                        bill.Transform.Rotate(bill.SpinEuler * dt, Space.Self);
                    }
                    bill.Transform.position = pos;
                }
            }
        }

        private void SpawnBillionaireStandingPerformer(
            Transform parent,
            string name,
            Vector3 daisLocalPos,
            float rotY,
            bool isEmployee,
            float grooveOffset,
            Material matGunRed,
            Material matGold,
            Material matGunGrip,
            Material matBillStack,
            Shader urpLit)
        {
            string[] prefNames = isEmployee
                ? new[] { "man_paramedic", "woman_paramedic", "man_casual" }
                : new[] { "man_casual", "man_business", "man_astronaut" };

            Quaternion baseRot = Quaternion.Euler(0f, rotY, 0f);
            Vector3 worldBase = parent.TransformPoint(daisLocalPos);

            if (TrySpawnCustomizedRoleCharacter(parent, name, worldBase, baseRot, isEmployee, prefNames, out GameObject root, out NpcCharacterAnimation anim, out Animator animator))
            {
                if (anim != null)
                {
                    ShowPreferredAnimation(anim, NpcAnimationState.Idle, NpcAnimationState.Wait);
                }
                if (animator != null)
                {
                    animator.Update(0.05f);
                    Transform visualRoot = ResolveActorVisualRoot(root.transform, animator);
                    GroundStandingCharacterToFloor(root.transform, visualRoot, animator, worldBase.y);
                }

                AttachBillionaireMoneyGun(animator, matGunRed, matGold, matGunGrip, matBillStack, out GameObject gunObj, out Transform muzzleTr);

                billionairePerformers.Add(new BillionairePerformer
                {
                    Root = root.transform,
                    BaseWorldPos = root.transform.position,
                    BaseWorldRot = baseRot,
                    Anim = anim,
                    Animator = animator,
                    MoneyGunObj = gunObj,
                    MoneyGunMuzzle = muzzleTr,
                    NextBillEmitTime = grooveOffset * 0.3f,
                    GrooveOffset = grooveOffset
                });
                return;
            }

            // 폴백: 프리팹 로스터가 없는 단독 씬용 스타일라이즈드 스탠딩 캐릭터
            Material matSuit = CreateRuntimeMat(urpLit, new Color(0.14f, 0.17f, 0.24f, 1f), 0.05f, 0.32f);
            Material matSkin = CreateRuntimeMat(urpLit, new Color(0.96f, 0.81f, 0.68f, 1f), 0f, 0.28f);
            Material matVest = CreateRuntimeMat(urpLit, new Color(0.18f, 0.56f, 0.86f, 1f), 0f, 0.30f);

            Transform ch = MakeGroup(name, parent).transform;
            ch.SetPositionAndRotation(worldBase, baseRot);
            MakeCyl("Leg_L", ch, new Vector3(-0.11f, 0.44f, 0f), new Vector3(0.13f, 0.44f, 0.13f), matSuit);
            MakeCyl("Leg_R", ch, new Vector3( 0.11f, 0.44f, 0f), new Vector3(0.13f, 0.44f, 0.13f), matSuit);
            MakeBox("Torso", ch, new Vector3(0f, 1.12f, 0f), new Vector3(0.42f, 0.54f, 0.24f), isEmployee ? matVest : matSuit);
            MakeSphere("Head", ch, new Vector3(0f, 1.56f, 0f), new Vector3(0.26f, 0.28f, 0.26f), matSkin);

            Transform fallbackGun = BuildMoneyGunGeometry(ch, matGunRed, matGold, matGunGrip, matBillStack, out Transform fallbackMuzzle);
            fallbackGun.localPosition = new Vector3(0.28f, 1.24f, 0.36f);

            billionairePerformers.Add(new BillionairePerformer
            {
                Root = ch,
                BaseWorldPos = worldBase,
                BaseWorldRot = baseRot,
                Anim = null,
                Animator = null,
                MoneyGunObj = fallbackGun.gameObject,
                MoneyGunMuzzle = fallbackMuzzle,
                NextBillEmitTime = grooveOffset * 0.3f,
                GrooveOffset = grooveOffset
            });
        }

        private void AttachBillionaireMoneyGun(
            Animator animator,
            Material matGunRed,
            Material matGold,
            Material matGunGrip,
            Material matBillStack,
            out GameObject gunObj,
            out Transform muzzleTr)
        {
            gunObj = null;
            muzzleTr = null;
            if (animator == null) return;

            Transform rightHand = animator.GetBoneTransform(HumanBodyBones.RightHand);
            if (rightHand == null) return;

            Transform socket = CreateRightHandWeaponSocket(animator, rightHand);
            socket.name = "MoneyGunSocket";
            Transform gun = BuildMoneyGunGeometry(socket, matGunRed, matGold, matGunGrip, matBillStack, out muzzleTr);
            gun.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            gunObj = gun.gameObject;
        }

        private Transform BuildMoneyGunGeometry(
            Transform parent,
            Material matGunRed,
            Material matGold,
            Material matGunGrip,
            Material matBillStack,
            out Transform muzzleTr)
        {
            Transform gun = MakeGroup("MoneyGunProp", parent).transform;

            // 손잡이 (손바닥 중심에 맞춰 그립)
            GameObject grip = MakeBox("GunGrip", gun, new Vector3(0f, -0.022f, -0.008f), new Vector3(0.032f, 0.098f, 0.044f), matGunGrip);
            grip.transform.localEulerAngles = new Vector3(-14f, 0f, 0f);
            // 레드 캐시건 본체 + 24K 골드 상단 뚜껑/트리밍 + 상단 지폐 뭉치
            MakeBox("GunBody", gun, new Vector3(0f, 0.042f, 0.068f), new Vector3(0.064f, 0.088f, 0.215f), matGunRed);
            MakeBox("GunGoldTopLid", gun, new Vector3(0f, 0.090f, 0.062f), new Vector3(0.068f, 0.016f, 0.175f), matGold);
            MakeBox("GunGoldMuzzleTrim", gun, new Vector3(0f, 0.056f, 0.178f), new Vector3(0.070f, 0.036f, 0.014f), matGold);
            MakeBox("GunLoadedBills", gun, new Vector3(0f, 0.094f, 0.055f), new Vector3(0.054f, 0.026f, 0.118f), matBillStack);

            GameObject muzzleObj = new GameObject("MoneyGunMuzzle");
            muzzleObj.transform.SetParent(gun, false);
            muzzleObj.transform.localPosition = new Vector3(0f, 0.058f, 0.195f);
            muzzleObj.transform.localRotation = Quaternion.identity;
            muzzleTr = muzzleObj.transform;
            return gun;
        }

        private void SpawnAngryPartTimerForBomb(
            Transform parent,
            Vector3 worldPos,
            Material matMetal,
            Material matLedGlow,
            Shader urpLit,
            out Transform actorRoot,
            out NpcCharacterAnimation anim,
            out Transform detonatorArmPivot)
        {
            detonatorArmPivot = null;
            if (TrySpawnCustomizedRoleCharacter(parent, "Ending_AngryEmployee", worldPos, Quaternion.identity,
                isEmployee: true,
                fallbackPreferredNames: new[] { "man_paramedic", "woman_paramedic", "man_casual" },
                out GameObject rootObj, out anim, out Animator animator))
            {
                actorRoot = rootObj.transform;
                ShowPreferredAnimation(anim, NpcAnimationState.Warn, NpcAnimationState.Idle);
                if (animator != null)
                {
                    animator.updateMode = AnimatorUpdateMode.UnscaledTime;
                    animator.Update(0.05f);
                }

                Transform rightHand = animator != null ? animator.GetBoneTransform(HumanBodyBones.RightHand) : null;
                if (rightHand != null)
                {
                    // 손가락·손등 기저로 계산된 오른손 손바닥 소켓에 기폭 스위치를 밀착 배치 (+Y 버튼/안테나가 엄지 쪽 -X를 향함)
                    Transform socket = CreateRightHandWeaponSocket(animator, rightHand);
                    socket.name = "DetonatorSocket";

                    Transform det = MakeGroup("DetonatorProp", socket).transform;
                    det.localPosition = new Vector3(0f, -0.014f, 0.006f);
                    det.localRotation = Quaternion.Euler(0f, 0f, 90f);
                    MakeBox("DetonatorBody", det, Vector3.zero, new Vector3(0.048f, 0.115f, 0.036f), matMetal);
                    MakeCyl("DetonatorAntenna", det, new Vector3(0.015f, 0.102f, 0f), new Vector3(0.010f, 0.062f, 0.010f), matMetal);
                    MakeCyl("DetonatorButton", det, new Vector3(0f, 0.066f, 0f), new Vector3(0.036f, 0.022f, 0.036f), matLedGlow);
                }
                return;
            }

            // 폴백: 스타일라이즈드 화난 알바생 + 기폭장치 팔 피벗
            Material matPants = CreateRuntimeMat(urpLit, new Color(0.16f, 0.17f, 0.22f, 1f), 0f, 0.22f);
            Material matVest = CreateRuntimeMat(urpLit, new Color(0.16f, 0.56f, 0.88f, 1f), 0f, 0.28f);
            Material matShirt = CreateRuntimeMat(urpLit, new Color(0.94f, 0.96f, 0.98f, 1f), 0f, 0.20f);
            Material matSkin = CreateRuntimeMat(urpLit, new Color(0.95f, 0.80f, 0.67f, 1f), 0f, 0.26f);
            Material matBlack = CreateRuntimeMat(urpLit, new Color(0.06f, 0.06f, 0.07f, 1f), 0.2f, 0.40f);

            Transform ch = MakeGroup("Ending_AngryEmployee_Fallback", parent).transform;
            ch.position = worldPos;
            actorRoot = ch;
            anim = null;

            MakeCyl("Leg_L", ch, new Vector3(-0.11f, 0.44f, 0f), new Vector3(0.13f, 0.44f, 0.13f), matPants);
            MakeCyl("Leg_R", ch, new Vector3( 0.11f, 0.44f, 0f), new Vector3(0.13f, 0.44f, 0.13f), matPants);
            MakeBox("VestTorso", ch, new Vector3(0f, 1.12f, 0f), new Vector3(0.42f, 0.54f, 0.24f), matVest);
            MakeBox("VestStripe", ch, new Vector3(0f, 1.15f, 0.125f), new Vector3(0.43f, 0.06f, 0.02f), matShirt);
            MakeCyl("Arm_L", ch, new Vector3(-0.28f, 1.05f, 0f), new Vector3(0.10f, 0.30f, 0.10f), matShirt);
            MakeSphere("Hand_L", ch, new Vector3(-0.28f, 0.74f, 0f), new Vector3(0.10f, 0.10f, 0.10f), matSkin);

            detonatorArmPivot = MakeGroup("DetonatorArm_Pivot", ch).transform;
            detonatorArmPivot.localPosition = new Vector3(0.28f, 1.32f, 0f);
            detonatorArmPivot.localEulerAngles = new Vector3(-28f, 0f, 0f);
            MakeCyl("Arm_R", detonatorArmPivot, new Vector3(0f, -0.25f, 0.05f), new Vector3(0.10f, 0.28f, 0.10f), matShirt);
            MakeSphere("Hand_R", detonatorArmPivot, new Vector3(0f, -0.52f, 0.09f), new Vector3(0.10f, 0.10f, 0.10f), matSkin);
            MakeBox("DetonatorBody", detonatorArmPivot, new Vector3(0f, -0.50f, 0.17f), new Vector3(0.09f, 0.15f, 0.07f), matMetal);
            MakeCyl("DetonatorAntenna", detonatorArmPivot, new Vector3(0.025f, -0.37f, 0.17f), new Vector3(0.012f, 0.09f, 0.012f), matMetal);
            MakeCyl("DetonatorButton", detonatorArmPivot, new Vector3(0f, -0.42f, 0.17f), new Vector3(0.05f, 0.03f, 0.05f), matLedGlow);

            Transform head = MakeGroup("Head", ch).transform;
            head.localPosition = new Vector3(0f, 1.56f, 0f);
            MakeSphere("Skull", head, Vector3.zero, new Vector3(0.26f, 0.28f, 0.26f), matSkin);
            MakeSphere("CapDome", head, new Vector3(0f, 0.08f, -0.01f), new Vector3(0.28f, 0.16f, 0.28f), matVest);
            MakeBox("CapBrim", head, new Vector3(0f, 0.06f, 0.14f), new Vector3(0.20f, 0.024f, 0.14f), matVest);
            MakeBox("AngryBrow_L", head, new Vector3(-0.058f, 0.048f, 0.128f), new Vector3(0.075f, 0.018f, 0.02f), matBlack).transform.localEulerAngles = new Vector3(0f, 0f, -22f);
            MakeBox("AngryBrow_R", head, new Vector3( 0.058f, 0.048f, 0.128f), new Vector3(0.075f, 0.018f, 0.02f), matBlack).transform.localEulerAngles = new Vector3(0f, 0f,  22f);
        }

        private void SpawnArsonistCharacterForEnding(
            Transform parent,
            Vector3 worldPos,
            Vector3 lookTarget,
            Material matMetal,
            Material matFlameGlow,
            Shader urpLit,
            out Transform actorRoot,
            out NpcCharacterAnimation anim)
        {
            Vector3 dir = lookTarget - worldPos;
            dir.y = 0f;
            Quaternion rot = dir.sqrMagnitude > 0.01f ? Quaternion.LookRotation(dir.normalized, Vector3.up) : Quaternion.Euler(0f, 180f, 0f);

            if (TrySpawnRosterCharacter(parent, "Ending_Arsonist", worldPos, rot,
                new[] { "man_hazard", "woman_hazard", "man_punk" },
                out GameObject rootObj, out anim, out _))
            {
                actorRoot = rootObj.transform;
                ShowPreferredAnimation(anim, NpcAnimationState.Run, NpcAnimationState.Walk);
                return;
            }

            Material matHoodie = CreateRuntimeMat(urpLit, new Color(0.11f, 0.11f, 0.14f, 1f), 0f, 0.20f);
            Material matPants = CreateRuntimeMat(urpLit, new Color(0.16f, 0.17f, 0.22f, 1f), 0f, 0.22f);
            Material matSkin = CreateRuntimeMat(urpLit, new Color(0.95f, 0.80f, 0.67f, 1f), 0f, 0.26f);
            Material matMask = CreateRuntimeMat(urpLit, new Color(0.06f, 0.06f, 0.07f, 1f), 0.2f, 0.40f);

            Transform ch = MakeGroup("Ending_Arsonist_Fallback", parent).transform;
            ch.SetPositionAndRotation(worldPos, rot);
            actorRoot = ch;
            anim = null;
            MakeCyl("Leg_L", ch, new Vector3(-0.11f, 0.44f, 0f), new Vector3(0.13f, 0.44f, 0.13f), matPants);
            MakeCyl("Leg_R", ch, new Vector3( 0.11f, 0.44f, 0f), new Vector3(0.13f, 0.44f, 0.13f), matPants);
            MakeBox("HoodieTorso", ch, new Vector3(0f, 1.12f, 0f), new Vector3(0.44f, 0.56f, 0.26f), matHoodie);
            MakeCyl("Arm_L", ch, new Vector3(-0.29f, 1.06f, 0.03f), new Vector3(0.11f, 0.30f, 0.11f), matHoodie);
            MakeCyl("Arm_R", ch, new Vector3( 0.29f, 1.08f, 0.10f), new Vector3(0.11f, 0.28f, 0.11f), matHoodie).transform.localEulerAngles = new Vector3(32f, 0f, 0f);
            MakeSphere("Head", ch, new Vector3(0f, 1.56f, 0f), new Vector3(0.25f, 0.27f, 0.25f), matSkin);
            MakeSphere("Hood", ch, new Vector3(0f, 1.59f, -0.02f), new Vector3(0.31f, 0.31f, 0.30f), matHoodie);
            MakeBox("FaceMask", ch, new Vector3(0f, 1.51f, 0.11f), new Vector3(0.18f, 0.10f, 0.06f), matMask);
            MakeBox("Lighter", ch, new Vector3(0.30f, 0.92f, 0.26f), new Vector3(0.04f, 0.08f, 0.03f), matMetal);
            MakeSphere("LighterFlame", ch, new Vector3(0.30f, 0.99f, 0.26f), new Vector3(0.05f, 0.08f, 0.05f), matFlameGlow);
        }

        private void SpawnKneelingCryingPlayerForArson(
            Transform parent,
            Vector3 worldPos,
            Vector3 lookTarget,
            float groundY,
            Shader urpLit)
        {
            Vector3 dir = lookTarget - worldPos;
            dir.y = 0f;
            Quaternion rot = dir.sqrMagnitude > 0.01f ? Quaternion.LookRotation(dir.normalized, Vector3.up) : Quaternion.Euler(0f, 180f, 0f);

            if (TrySpawnCustomizedRoleCharacter(parent, "Ending_Player_KneelingCrying", worldPos, rot,
                isEmployee: false,
                fallbackPreferredNames: new[] { "man_casual", "man_astronaut", "man_business" },
                out GameObject rootObj, out NpcCharacterAnimation anim, out Animator animator))
            {
                if (anim != null) anim.Show(NpcAnimationState.Idle);
                KneelingCryingPoseDriver driver = rootObj.AddComponent<KneelingCryingPoseDriver>();
                driver.Configure(animator, groundY);
                return;
            }

            // 폴백: 스타일라이즈드 무릎 꿇고 오열하는 사장님
            Material matShirt = CreateRuntimeMat(urpLit, new Color(0.92f, 0.93f, 0.95f, 1f), 0f, 0.24f);
            Material matPants = CreateRuntimeMat(urpLit, new Color(0.16f, 0.18f, 0.24f, 1f), 0f, 0.22f);
            Material matSkin = CreateRuntimeMat(urpLit, new Color(0.95f, 0.80f, 0.67f, 1f), 0f, 0.26f);
            Material matHair = CreateRuntimeMat(urpLit, new Color(0.16f, 0.13f, 0.11f, 1f), 0f, 0.35f);

            Transform ch = MakeGroup("Ending_Player_KneelingFallback", parent).transform;
            ch.SetPositionAndRotation(worldPos, rot);
            foreach (float side in new[] { -0.12f, 0.12f })
            {
                GameObject shin = MakeCyl("Shin", ch, new Vector3(side, 0.08f, -0.22f), new Vector3(0.11f, 0.24f, 0.11f), matPants);
                shin.transform.localEulerAngles = new Vector3(84f, 0f, 0f);
                MakeCyl("Thigh", ch, new Vector3(side, 0.30f, -0.02f), new Vector3(0.13f, 0.22f, 0.13f), matPants);
            }
            Transform upper = MakeGroup("UpperSob", ch).transform;
            upper.localPosition = new Vector3(0f, 0.50f, -0.02f);
            upper.localEulerAngles = new Vector3(36f, 0f, 0f);
            MakeBox("Torso", upper, new Vector3(0f, 0.26f, 0f), new Vector3(0.40f, 0.48f, 0.24f), matShirt);
            MakeSphere("Head", upper, new Vector3(0f, 0.64f, 0.08f), new Vector3(0.25f, 0.27f, 0.25f), matSkin);
            MakeSphere("Hair", upper, new Vector3(0f, 0.69f, 0.05f), new Vector3(0.26f, 0.22f, 0.26f), matHair);
            foreach (float side in new[] { -1f, 1f })
            {
                GameObject arm = MakeCyl("Arm", upper, new Vector3(side * 0.20f, 0.46f, 0.18f), new Vector3(0.09f, 0.24f, 0.09f), matShirt);
                arm.transform.localEulerAngles = new Vector3(-35f, 0f, side * 24f);
                MakeSphere("Hand", upper, new Vector3(side * 0.09f, 0.60f, 0.21f), new Vector3(0.09f, 0.09f, 0.09f), matSkin);
            }
            KneelingCryingPoseDriver fallbackDriver = ch.gameObject.AddComponent<KneelingCryingPoseDriver>();
            fallbackDriver.ConfigureFallback(upper);
        }

        private static CharacterAppearance ResolveCustomizedRoleAppearance(bool isEmployee)
        {
            if (isEmployee)
            {
                GameObject empObj = GameObject.Find("Demo_Employee_NPC");
                if (empObj != null && empObj.TryGetComponent(out CharacterAppearance onEmp))
                {
                    return onEmp;
                }
            }
            else
            {
                GameObject rigObj = GameObject.Find("PlayerRig");
                if (rigObj != null && rigObj.TryGetComponent(out CharacterAppearance onRig))
                {
                    return onRig;
                }
            }

            CharacterAppearance[] all = FindObjectsByType<CharacterAppearance>(FindObjectsInactive.Include);
            for (int i = 0; i < all.Length; i++)
            {
                CharacterAppearance candidate = all[i];
                if (candidate == null) continue;
                if (candidate.IsEmployeeRole == isEmployee)
                {
                    return candidate;
                }
            }

            return null;
        }

        private bool TrySpawnCustomizedRoleCharacter(
            Transform parent,
            string objName,
            Vector3 worldPos,
            Quaternion worldRot,
            bool isEmployee,
            string[] fallbackPreferredNames,
            out GameObject rootObj,
            out NpcCharacterAnimation anim,
            out Animator animator)
        {
            rootObj = null;
            anim = null;
            animator = null;

            CharacterAppearance appearance = ResolveCustomizedRoleAppearance(isEmployee);
            GameObject activeVisual = appearance != null ? appearance.ActiveVisual : null;
            if (appearance != null && activeVisual != null)
            {
                NpcPopulationController pop = FindAnyObjectByType<NpcPopulationController>(FindObjectsInactive.Include);
                NpcCharacterRoster roster = pop != null ? PopRosterField?.GetValue(pop) as NpcCharacterRoster : null;
                RuntimeAnimatorController controller = roster != null ? RosterAnimatorField?.GetValue(roster) as RuntimeAnimatorController : null;

                rootObj = new GameObject(objName);
                rootObj.transform.SetParent(parent, false);
                rootObj.transform.SetPositionAndRotation(worldPos, worldRot);

                GameObject staging = new GameObject("Staging");
                staging.transform.SetParent(rootObj.transform, false);
                staging.SetActive(false);

                GameObject visual = Instantiate(activeVisual, staging.transform, false);
                visual.name = activeVisual.name;
                visual.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
                visual.transform.localScale = Vector3.one;

                MonoBehaviour[] mbs = visual.GetComponentsInChildren<MonoBehaviour>(true);
                for (int i = 0; i < mbs.Length; i++)
                {
                    if (mbs[i] != null && !(mbs[i] is NpcCharacterAnimation))
                    {
                        DestroyImmediate(mbs[i]);
                    }
                }
                NavMeshAgent[] agents = visual.GetComponentsInChildren<NavMeshAgent>(true);
                for (int i = 0; i < agents.Length; i++)
                {
                    if (agents[i] != null) DestroyImmediate(agents[i]);
                }
                Collider[] cols = visual.GetComponentsInChildren<Collider>(true);
                for (int i = 0; i < cols.Length; i++)
                {
                    if (cols[i] != null) DestroyImmediate(cols[i]);
                }

                // 1인칭 ShadowsOnly로 숨겨져 있던 플레이어 모델·헤어까지 모두 정상 렌더링되도록 복원하고 현재 외형 옵션 재적용
                Renderer[] renderers = visual.GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < renderers.Length; i++)
                {
                    if (renderers[i] != null)
                    {
                        renderers[i].enabled = true;
                        renderers[i].shadowCastingMode = ShadowCastingMode.On;
                    }
                }

                appearance.ApplyCurrentSelectionTo(visual, forceVisibleShadows: true);

                // 재적용된 헤어 부착물 포함 모든 렌더러 가시성 보장
                Renderer[] updatedRenderers = visual.GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < updatedRenderers.Length; i++)
                {
                    if (updatedRenderers[i] != null)
                    {
                        updatedRenderers[i].enabled = true;
                        updatedRenderers[i].shadowCastingMode = ShadowCastingMode.On;
                    }
                }

                visual.SetActive(true);
                visual.transform.SetParent(rootObj.transform, false);
                staging.transform.SetParent(null, false);
                DestroyImmediate(staging);

                animator = visual.GetComponentInChildren<Animator>(true);
                if (animator != null)
                {
                    if (controller != null)
                    {
                        animator.runtimeAnimatorController = controller;
                    }
                    animator.applyRootMotion = false;
                    animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                    animator.updateMode = AnimatorUpdateMode.UnscaledTime;
                    animator.enabled = true;

                    anim = animator.GetComponent<NpcCharacterAnimation>();
                    if (anim == null) anim = animator.gameObject.AddComponent<NpcCharacterAnimation>();
                    return true;
                }

                Destroy(rootObj);
                rootObj = null;
            }

            return TrySpawnRosterCharacter(parent, objName, worldPos, worldRot, fallbackPreferredNames, out rootObj, out anim, out animator);
        }

        private static Transform ResolveActorVisualRoot(Transform actorRoot, Animator actorAnimator)
        {
            if (actorRoot == null) return null;

            if (actorAnimator != null)
            {
                Transform tr = actorAnimator.transform;
                while (tr != null && tr.parent != actorRoot)
                {
                    tr = tr.parent;
                }
                if (tr != null)
                {
                    return tr;
                }
            }

            return actorRoot.childCount > 0 ? actorRoot.GetChild(0) : null;
        }

        private bool TrySpawnRosterCharacter(
            Transform parent,
            string objName,
            Vector3 worldPos,
            Quaternion worldRot,
            string[] preferredNames,
            out GameObject rootObj,
            out NpcCharacterAnimation anim,
            out Animator animator)
        {
            rootObj = null;
            anim = null;
            animator = null;

            NpcPopulationController pop = FindAnyObjectByType<NpcPopulationController>(FindObjectsInactive.Include);
            NpcCharacterRoster roster = pop != null ? PopRosterField?.GetValue(pop) as NpcCharacterRoster : null;
            if (roster == null) return false;

            GameObject[] prefabs = RosterPrefabsField?.GetValue(roster) as GameObject[];
            RuntimeAnimatorController controller = RosterAnimatorField?.GetValue(roster) as RuntimeAnimatorController;
            if (prefabs == null || prefabs.Length == 0 || controller == null) return false;

            GameObject chosen = null;
            for (int p = 0; p < preferredNames.Length && chosen == null; p++)
            {
                string pref = preferredNames[p];
                for (int i = 0; i < prefabs.Length; i++)
                {
                    GameObject src = prefabs[i];
                    if (src == null) continue;
                    if (src.name.IndexOf(pref, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    Animator srcAnim = src.GetComponentInChildren<Animator>(true);
                    if (srcAnim != null && srcAnim.avatar != null && srcAnim.avatar.isHuman && srcAnim.avatar.isValid)
                    {
                        chosen = src;
                        break;
                    }
                }
            }

            if (chosen == null) return false;

            rootObj = new GameObject(objName);
            rootObj.transform.SetParent(parent, false);
            rootObj.transform.SetPositionAndRotation(worldPos, worldRot);

            GameObject visual = Instantiate(chosen, rootObj.transform, false);
            visual.name = chosen.name;
            visual.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);

            // RequireComponent(CharacterController) 의존 스크립트(People_WanderScript 등)를 먼저 제거한 뒤
            // NavMeshAgent·CharacterController·Collider를 제거해 콘솔 경고 없이 깔끔하게 정리한다.
            MonoBehaviour[] mbs = visual.GetComponentsInChildren<MonoBehaviour>(true);
            for (int i = 0; i < mbs.Length; i++)
            {
                if (mbs[i] != null && !(mbs[i] is NpcCharacterAnimation))
                {
                    DestroyImmediate(mbs[i]);
                }
            }
            NavMeshAgent[] agents = visual.GetComponentsInChildren<NavMeshAgent>(true);
            for (int i = 0; i < agents.Length; i++)
            {
                if (agents[i] != null) DestroyImmediate(agents[i]);
            }
            Collider[] cols = visual.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cols.Length; i++)
            {
                if (cols[i] != null) DestroyImmediate(cols[i]);
            }

            animator = visual.GetComponentInChildren<Animator>(true);
            if (animator == null)
            {
                Destroy(rootObj);
                rootObj = null;
                return false;
            }

            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            animator.enabled = true;

            anim = animator.GetComponent<NpcCharacterAnimation>();
            if (anim == null) anim = animator.gameObject.AddComponent<NpcCharacterAnimation>();
            return true;
        }

        // =========================================================================
        // Disaster Props (Time Bomb, Debris, Red Gasoline Canister)
        // =========================================================================

        private void BuildTimeBombProp(
            Transform parent,
            Vector3 worldPos,
            Material matRed,
            Material matMetal,
            Material matBlack,
            Material matLedGlow,
            out GameObject bombObj,
            out Light ledLight)
        {
            bombObj = new GameObject("01_TimeBomb");
            bombObj.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            bombObj.transform.localScale = Vector3.one;

            float ledHeight = 0.26f;
            float lightHeight = 0.35f;

            GameObject bombPrefab = Resources.Load<GameObject>("Endings/Props/TimeBomb");
            if (bombPrefab != null)
            {
                GameObject model = Instantiate(bombPrefab, bombObj.transform, false);
                model.name = "TimeBombAsset";
                // 아날로그 타이머 시계면이 외부 엔딩 카메라(+Z)를 정면으로 향하도록 정렬
                model.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.Euler(0f, -127f, 0f));
                model.transform.localScale = Vector3.one;

                StripRuntimePropPhysics(model);

                if (TryComputePropBounds(model, out Bounds rawBounds) && rawBounds.size.y > 0.001f)
                {
                    const float targetHeight = 0.48f;
                    float scaleFactor = targetHeight / rawBounds.size.y;
                    model.transform.localScale = Vector3.one * scaleFactor;

                    if (TryComputePropBounds(model, out Bounds scaledBounds))
                    {
                        model.transform.localPosition -= new Vector3(scaledBounds.center.x, scaledBounds.min.y, scaledBounds.center.z);
                        ledHeight = scaledBounds.size.y + 0.015f;
                        lightHeight = scaledBounds.size.y + 0.10f;
                    }
                }

                MakeSphere("TimerLED", bombObj.transform, new Vector3(0f, ledHeight, 0.04f), new Vector3(0.038f, 0.038f, 0.038f), matLedGlow);
            }
            else
            {
                Vector3[] sticks =
                {
                    new Vector3(-0.09f, 0.08f, 0f), new Vector3(0f, 0.08f, 0f), new Vector3(0.09f, 0.08f, 0f),
                    new Vector3(-0.045f, 0.15f, 0f), new Vector3(0.045f, 0.15f, 0f)
                };
                for (int i = 0; i < sticks.Length; i++)
                {
                    GameObject st = MakeCyl("Dynamite_" + i, bombObj.transform, sticks[i], new Vector3(0.075f, 0.22f, 0.075f), matRed);
                    st.transform.localEulerAngles = new Vector3(90f, 0f, 0f);
                }

                MakeBox("Band_1", bombObj.transform, new Vector3(0f, 0.11f, -0.10f), new Vector3(0.28f, 0.16f, 0.05f), matBlack);
                MakeBox("Band_2", bombObj.transform, new Vector3(0f, 0.11f,  0.10f), new Vector3(0.28f, 0.16f, 0.05f), matBlack);
                MakeBox("TimerBox", bombObj.transform, new Vector3(0f, 0.21f, 0f), new Vector3(0.18f, 0.07f, 0.14f), matMetal);
                MakeSphere("TimerLED", bombObj.transform, new Vector3(0f, 0.26f, 0.03f), new Vector3(0.05f, 0.05f, 0.05f), matLedGlow);
            }

            bombObj.transform.SetParent(parent, false);
            bombObj.transform.position = worldPos;
            ledLight = CreateWorldPointLight(bombObj.transform, "BombBlinkLight", worldPos + new Vector3(0f, lightHeight, 0.15f), Color.red, 5.5f, 5f);
        }

        private void BuildBombDebrisCluster(Transform parent, float cx, float storeWidth, float frontZ, float groundY, Material matGlass, Material matCharred, Shader urpLit)
        {
            const int count = 36;
            Transform debrisGroup = MakeGroup("03_FlyingDebris", parent).transform;
            bombDebrisBodies = new Rigidbody[count];
            bombDebrisInitPos = new Vector3[count];
            bombDebrisInitRot = new Quaternion[count];

            Material matSignChunk = CreateRuntimeMat(urpLit, new Color(0.08f, 0.14f, 0.24f, 1f), 0.15f, 0.30f);
            Material matConcreteChunk = CreateRuntimeMat(urpLit, new Color(0.32f, 0.30f, 0.28f, 1f), 0.02f, 0.18f);

            float halfSpan = Mathf.Min(6.8f, storeWidth * 0.46f);
            for (int i = 0; i < count; i++)
            {
                int kind = i % 4;
                GameObject g = GameObject.CreatePrimitive(PrimitiveType.Cube);
                g.name = "Debris_" + i;
                g.transform.SetParent(debrisGroup, false);
                float x = Mathf.Lerp(cx - halfSpan, cx + halfSpan, i / (float)(count - 1));
                float y = groundY + 0.55f + (i % 5) * 0.52f;
                float z = frontZ + 0.35f + (i % 3) * 0.22f;
                g.transform.position = new Vector3(x, y, z);

                if (kind == 0)
                {
                    g.transform.localScale = new Vector3(0.36f, 0.28f, 0.03f);
                }
                else if (kind == 1)
                {
                    g.transform.localScale = new Vector3(0.45f + (i % 3) * 0.14f, 0.18f, 0.28f);
                }
                else
                {
                    g.transform.localScale = new Vector3(0.32f + (i % 3) * 0.12f, 0.22f + (i % 2) * 0.14f, 0.26f);
                }

                Renderer r = g.GetComponent<Renderer>();
                if (r != null)
                {
                    r.sharedMaterial = kind == 0
                        ? matGlass
                        : (kind == 1 ? matSignChunk : (kind == 2 ? matCharred : matConcreteChunk));
                }

                Rigidbody rb = g.AddComponent<Rigidbody>();
                rb.mass = kind == 0 ? 0.55f : 1.45f;
                rb.isKinematic = true;

                bombDebrisInitPos[i] = g.transform.position;
                bombDebrisInitRot[i] = g.transform.rotation;
                bombDebrisBodies[i] = rb;
                g.SetActive(false);
            }
        }

        private void LaunchBombDebris(Vector3 explosionCenter, float force, float radius)
        {
            for (int i = 0; i < bombDebrisBodies.Length; i++)
            {
                Rigidbody rb = bombDebrisBodies[i];
                if (rb == null) continue;
                rb.gameObject.SetActive(true);
                rb.isKinematic = false;
                rb.AddExplosionForce(force, explosionCenter, radius, 1.4f, ForceMode.Impulse);
                rb.AddTorque(Random.insideUnitSphere * 8f, ForceMode.Impulse);
            }
        }

        private void TriggerBombShake(float duration, float magnitude)
        {
            bombShakeTime = Mathf.Max(bombShakeTime, duration);
            bombShakeMagnitude = Mathf.Max(bombShakeMagnitude, magnitude);
        }

        private static void BuildRedGasolineCanister(Transform parent, Vector3 worldPos, float rotY, Material matRed, Material matMetal, Material matYellow)
        {
            GameObject canObj = new GameObject("GasolineCanister");
            Transform can = canObj.transform;
            can.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            can.localScale = Vector3.one;

            GameObject gasPrefab = Resources.Load<GameObject>("Tools/GasCan/GasCan");
            if (gasPrefab != null)
            {
                GameObject model = Instantiate(gasPrefab, can, false);
                model.name = "GasCanAsset";
                StripRuntimePropPhysics(model);

                if (TryComputePropBounds(model, out Bounds rawBounds) && rawBounds.size.y > 0.001f)
                {
                    const float targetHeight = 0.46f;
                    float scaleFactor = targetHeight / rawBounds.size.y;
                    model.transform.localScale *= scaleFactor;

                    if (TryComputePropBounds(model, out Bounds scaledBounds))
                    {
                        model.transform.localPosition -= new Vector3(scaledBounds.center.x, scaledBounds.min.y, scaledBounds.center.z);
                    }
                }
            }
            else
            {
                MakeBox("Body", can, new Vector3(0f, 0.20f, 0f), new Vector3(0.28f, 0.36f, 0.16f), matRed);
                MakeBox("HazardStripe", can, new Vector3(0f, 0.20f, 0f), new Vector3(0.286f, 0.06f, 0.166f), matYellow);
                MakeBox("HandleTop", can, new Vector3(-0.04f, 0.42f, 0f), new Vector3(0.18f, 0.04f, 0.05f), matRed);
                MakeBox("HandlePost_L", can, new Vector3(-0.11f, 0.39f, 0f), new Vector3(0.04f, 0.05f, 0.05f), matRed);
                MakeBox("HandlePost_R", can, new Vector3(0.03f, 0.39f, 0f), new Vector3(0.04f, 0.05f, 0.05f), matRed);
                GameObject spout = MakeCyl("Spout", can, new Vector3(0.11f, 0.42f, 0f), new Vector3(0.04f, 0.08f, 0.04f), matMetal);
                spout.transform.localEulerAngles = new Vector3(0f, 0f, -24f);
            }

            can.SetParent(parent, false);
            can.position = worldPos;
            can.eulerAngles = new Vector3(0f, rotY, 0f);
        }

        private static Transform FindChildRecursiveByName(Transform root, string targetName)
        {
            if (root == null || string.IsNullOrEmpty(targetName)) return null;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform child = root.GetChild(i);
                if (child == null) continue;
                if (string.Equals(child.name, targetName, StringComparison.OrdinalIgnoreCase)) return child;
                Transform found = FindChildRecursiveByName(child, targetName);
                if (found != null) return found;
            }
            return null;
        }

        private static void StripRuntimePropPhysics(GameObject obj)
        {
            if (obj == null) return;
            Collider[] cols = obj.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cols.Length; i++)
            {
                if (cols[i] != null) Destroy(cols[i]);
            }
            Rigidbody[] rbs = obj.GetComponentsInChildren<Rigidbody>(true);
            for (int i = 0; i < rbs.Length; i++)
            {
                if (rbs[i] != null) Destroy(rbs[i]);
            }
        }

        private static bool TryComputePropBounds(GameObject root, out Bounds combined)
        {
            combined = default;
            if (root == null) return false;
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            bool hasBounds = false;
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null) continue;
                if (!hasBounds)
                {
                    combined = r.bounds;
                    hasBounds = true;
                }
                else
                {
                    combined.Encapsulate(r.bounds);
                }
            }
            return hasBounds;
        }

        // =========================================================================
        // Letterbox Cinematic Overlay HUD
        // =========================================================================

        private void BuildCinematicLetterboxHud(
            EmployeePersonaSetupData persona,
            string initialAiQuote,
            int retryDayNumber,
            bool canRetryCurrent,
            bool canRetryPrevious,
            Action<GameOverRetryChoice> onRetry)
        {
            const float controlRightInset = 68f;
            bool showRetryOptions = onRetry != null;
            hudCanvasObj = new GameObject("EndingCinematicHudCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            hudCanvasObj.transform.SetParent(stageRoot.transform, false);

            Canvas canvas = hudCanvasObj.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 58;

            CanvasScaler scaler = hudCanvasObj.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            Font uiFont = ResolveUiFont();

            // 상단 시네마틱 레터박스
            GameObject topBar = CreateUiPanel("TopLetterbox", hudCanvasObj.transform, new Color(0.02f, 0.03f, 0.05f, 0.82f));
            RectTransform topRt = topBar.GetComponent<RectTransform>();
            topRt.anchorMin = new Vector2(0f, 1f);
            topRt.anchorMax = new Vector2(1f, 1f);
            topRt.pivot = new Vector2(0.5f, 1f);
            topRt.offsetMin = new Vector2(-32f, -84f);
            topRt.offsetMax = new Vector2(32f, 12f);

            Color accentColor = activeEndingType == StoreEndingType.NormalEnding1_SuccessLowStress
                ? new Color(1.00f, 0.86f, 0.36f, 1f)
                : (activeEndingType == StoreEndingType.NormalEnding2_SuccessHighStress
                    ? new Color(0.92f, 0.32f, 0.28f, 1f)
                    : new Color(1.00f, 0.44f, 0.28f, 1f));

            string shortTitle = activeEndingType == StoreEndingType.NormalEnding1_SuccessLowStress
                ? "★  진엔딩  ·  억만장자 편의점 신화 달성!"
                : (activeEndingType == StoreEndingType.NormalEnding2_SuccessHighStress
                    ? "노말엔딩 2  ·  고독한 성공 — 홀로 남은 억만장자"
                    : (activeEndingType == StoreEndingType.BadEnding1_TargetShortfall
                        ? "매출 실패 엔딩  ·  목표 금액 미달 — 본사 추심원 강제 사출"
                        : (activeEndingType == StoreEndingType.BadEnding2_StressOverflow
                            ? "폭발 엔딩  ·  알바생 스트레스 100 폭주 — 편의점 폭탄 테러"
                            : "화재 엔딩  ·  방화범 신고 실패 — 편의점 전소")));

            if (showRetryOptions)
            {
                shortTitle = $"{retryDayNumber}일차 게임 오버  ·  {shortTitle}";
            }

            hudTitleText = CreateUiLabel("TitleText", topBar.transform, uiFont, shortTitle, 30, accentColor, TextAnchor.MiddleCenter);
            StretchRect(hudTitleText.rectTransform, 48f, 8f, -48f, -14f);

            if (activeEndingType == StoreEndingType.BadEnding1_TargetShortfall)
            {
                GameObject flashObj = CreateUiPanel("ShortfallImpactFlash", hudCanvasObj.transform, new Color(0.75f, 0.04f, 0.04f, 0f));
                StretchRect(flashObj.GetComponent<RectTransform>(), 0f, 0f, 0f, 0f);
                flashObj.transform.SetAsFirstSibling();
                shortfallImpactFlashImg = flashObj.GetComponent<Image>();
            }

            // 하단 레터박스에 알바 대사와 엔딩 조작을 배치한다.
            GameObject botBar = CreateUiPanel("BottomLetterbox", hudCanvasObj.transform, new Color(0.02f, 0.03f, 0.05f, 0.88f));
            RectTransform botRt = botBar.GetComponent<RectTransform>();
            botRt.anchorMin = new Vector2(0f, 0f);
            botRt.anchorMax = new Vector2(1f, 0f);
            botRt.pivot = new Vector2(0.5f, 0f);
            botRt.offsetMin = new Vector2(-32f, -12f);
            botRt.offsetMax = new Vector2(32f, showRetryOptions ? 240f : 152f);

            string empName = string.IsNullOrWhiteSpace(persona.EmployeeName)
                ? EmployeePersonaPresets.Preset1Name
                : persona.EmployeeName.Trim();
            string empTraits = string.IsNullOrWhiteSpace(persona.PersonalityTraits)
                ? EmployeePersonaPresets.Preset1Traits
                : persona.PersonalityTraits.Trim();

            hudNameText = CreateUiLabel(
                "NameText",
                botBar.transform,
                uiFont,
                $"이름 : {empName}",
                22,
                accentColor,
                TextAnchor.MiddleLeft);
            SetAnchored(hudNameText.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(68f, -14f), new Vector2(1240f, 34f));

            hudTraitsText = CreateUiLabel(
                "TraitsText",
                botBar.transform,
                uiFont,
                $"성격 : {empTraits}",
                19,
                new Color(0.90f, 0.94f, 0.98f, 0.96f),
                TextAnchor.MiddleLeft);
            SetAnchored(hudTraitsText.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(68f, -52f), new Vector2(1240f, 32f));

            string quotePrefix = activeEndingType == StoreEndingType.NormalEnding2_SuccessHighStress
                ? "남겨진 핏자국 메시지"
                : "AI 마지막 한마디";
            Color quoteColor = activeEndingType == StoreEndingType.NormalEnding2_SuccessHighStress
                ? new Color(0.96f, 0.38f, 0.36f, 1f)
                : new Color(0.68f, 0.94f, 1.00f, 1f);
            hudAiQuoteText = CreateUiLabel(
                "AiQuoteText",
                botBar.transform,
                uiFont,
                $"{quotePrefix} : \"{initialAiQuote}\"",
                20,
                quoteColor,
                TextAnchor.MiddleLeft);
            hudAiQuoteText.horizontalOverflow = HorizontalWrapMode.Wrap;
            SetAnchored(hudAiQuoteText.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(68f, -88f), new Vector2(1280f, 44f));

            string hintLine = activeEndingType == StoreEndingType.BadEnding2_StressOverflow
                ? "[1/2/3] 시점 · [Space] 정지 · [R] 재폭파"
                : (activeEndingType == StoreEndingType.BadEnding1_TargetShortfall
                    ? "[1/2/3] 시점 · [Space] 정지 · [R] 다시 보기"
                    : "[1/2/3] 시점 전환 · [Space] 자동/수동");
            hudHintText = CreateUiLabel("HintText", botBar.transform, uiFont, hintLine, 14, new Color(0.66f, 0.75f, 0.85f, 0.85f), TextAnchor.MiddleRight);
            SetAnchored(hudHintText.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-controlRightInset, -16f), new Vector2(440f, 24f));

            Button reportBtn = CreateUiButton(botBar.transform, uiFont, "엔딩 리포트", new Vector2(-286f, -52f), new Vector2(176f, 54f), new Color(0.20f, 0.36f, 0.56f, 1f), () => onToggleReportCallback?.Invoke());
            hudToggleReportBtnLabel = reportBtn.GetComponentInChildren<Text>(true);

            CreateUiButton(botBar.transform, uiFont, "메인 화면으로", new Vector2(-controlRightInset, -52f), new Vector2(200f, 54f), new Color(0.46f, 0.24f, 0.28f, 1f), () => onReturnLobbyCallback?.Invoke());

            if (showRetryOptions)
            {
                const float retryRowWidth = 560f;
                float retryTextRightInset = controlRightInset + retryRowWidth + 24f;
                ReserveSpaceForRetryButtons(hudNameText.rectTransform, retryTextRightInset);
                ReserveSpaceForRetryButtons(hudTraitsText.rectTransform, retryTextRightInset);
                ReserveSpaceForRetryButtons(hudAiQuoteText.rectTransform, retryTextRightInset);

                var retryOptions = new GameOverRetryButtons(botBar.transform, uiFont, 22);
                Vector2 topRight = Vector2.one;
                SetAnchored(retryOptions.Root, topRight, topRight, topRight, new Vector2(-controlRightInset, -112f), new Vector2(retryRowWidth, 56f));
                retryOptions.Configure(canRetryCurrent, canRetryPrevious, onRetry);
            }

            RefreshHudVisibility();
        }

        private static void ReserveSpaceForRetryButtons(RectTransform text, float rightInset)
        {
            text.anchorMax = Vector2.one;
            text.sizeDelta = new Vector2(-text.anchoredPosition.x - rightInset, text.sizeDelta.y);
        }

        private void RequestLiveAiEndingReaction(StoreEndingType endingType, EmployeePersonaSetupData persona, float endingStress)
        {
            CancelLiveAiEndingDialogue();
            aiEndingDialogueCts = new CancellationTokenSource();
            CancellationToken ct = aiEndingDialogueCts.Token;
            _ = FetchLiveAiEndingReactionAsync(endingType, persona, endingStress, ct);
        }

        private void CancelLiveAiEndingDialogue()
        {
            if (aiEndingDialogueCts == null) return;
            try
            {
                aiEndingDialogueCts.Cancel();
            }
            catch
            {
                // Ignore cancellation exceptions
            }
            aiEndingDialogueCts.Dispose();
            aiEndingDialogueCts = null;
        }

        private async Task FetchLiveAiEndingReactionAsync(
            StoreEndingType endingType,
            EmployeePersonaSetupData persona,
            float endingStress,
            CancellationToken ct)
        {
            try
            {
                Type voiceType = Type.GetType("EmployeeVoice.VoiceMovementIntegration, Assembly-CSharp");
                if (voiceType == null) return;

                Object found = FindAnyObjectByType(voiceType);
                if (!(found is MonoBehaviour voiceMb) || !voiceMb.isActiveAndEnabled) return;

                MethodInfo method = voiceType.GetMethod(
                    "RequestEndingReactionDialogueAsync",
                    BindingFlags.Public | BindingFlags.Instance);
                if (method == null) return;

                object taskObj = method.Invoke(voiceMb, new object[] { endingType, persona, endingStress, ct });
                if (!(taskObj is Task<string> dialogueTask)) return;

                string aiLine = await dialogueTask.ConfigureAwait(true);
                if (ct.IsCancellationRequested || !isPlaying || hudAiQuoteText == null) return;
                if (!string.IsNullOrWhiteSpace(aiLine))
                {
                    hudAiQuoteText.text = $"AI 마지막 한마디 : \"{aiLine.Trim()}\"";
                }
            }
            catch (OperationCanceledException)
            {
                // Normal cancellation on exit
            }
            catch
            {
                // Offline or gateway unavailable — keep immediate fallback quote cleanly
            }
        }

        private static string BuildFallbackEndingReactionQuote(
            StoreEndingType endingType,
            EmployeePersonaSetupData persona,
            string lastInGameDialogue)
        {
            switch (endingType)
            {
                case StoreEndingType.NormalEnding1_SuccessLowStress:
                    switch (persona.Profile.Archetype)
                    {
                        case PersonaArchetype.LazyComplainer:
                            return "사장님이 쉴 땐 확실히 쉬게 해주셔서 여기까지 버텼네요. 돈방석, 꽤 편한데요?";
                        case PersonaArchetype.FragileTimid:
                            return "다정하게 이끌어 주셔서 감사했어요 사장님! 우리 정말 해냈어요!";
                        case PersonaArchetype.LiteralRigid:
                            return "사장님의 정확한 업무 지시 덕분에 7일 완수 및 최고 매출을 달성했습니다.";
                        case PersonaArchetype.PassionateHasty:
                            return "사장님! 우리가 해냈습니다! 이제 대한민국 1등 편의점 왕국 갑시다!";
                        default:
                            return "사장님과 함께한 7일이 최고의 시간이었습니다! 이제 같이 억만장자 누려보시죠!";
                    }

                case StoreEndingType.NormalEnding2_SuccessHighStress:
                    return "너혼자 잘먹고 잘살아라";

                case StoreEndingType.BadEnding1_TargetShortfall:
                    switch (persona.Profile.Archetype)
                    {
                        case PersonaArchetype.LazyComplainer:
                            return "사장님, 목표 매출 못 채우면 본사에서 진짜 온다니까요... 무서워서 먼저 퇴근할게요.";
                        case PersonaArchetype.FragileTimid:
                            return "사, 사장님!! 양복 입은 분들이 오셨어요... 제발 무사하셨으면 좋겠는데...!";
                        case PersonaArchetype.LiteralRigid:
                            return "일일 목표 매출 미달 확정. 본사 계약 조항에 따라 점장 강제 해임 절차가 집행되었습니다.";
                        case PersonaArchetype.PassionateHasty:
                            return "사장님! 조금만 더 팔았으면 됐는데... 본사 사람들이 너무 무자비하네요!";
                        default:
                            return "사장님, 목표 매출을 채우지 못해 본사 추심원들이 찾아왔습니다...";
                    }

                case StoreEndingType.BadEnding2_StressOverflow:
                    switch (persona.Profile.Archetype)
                    {
                        case PersonaArchetype.LazyComplainer:
                            return "이 블랙 기업 편의점, 귀찮아서라도 그냥 확 날려버렸습니다. 수고하세요.";
                        case PersonaArchetype.FragileTimid:
                            return "더는 못 참아요... 매일 괴롭히시더니, 이제 전부 끝내버릴래요!";
                        case PersonaArchetype.LiteralRigid:
                            return "근로 환경 한계치 100% 초과. 계약 파기 및 시설 철거를 집행합니다.";
                        case PersonaArchetype.PassionateHasty:
                            return "열정까지 다 태워버리게 만드시더니! 이 가게도 같이 불태워 드리죠!";
                        default:
                            return "더 이상은 못 해 먹겠어요! 이 블랙 기업 편의점, 직접 수습하세요!";
                    }

                case StoreEndingType.BadEnding3_Arsonist:
                    if (!string.IsNullOrWhiteSpace(lastInGameDialogue))
                    {
                        return $"사장님! 전화기로 112 신고했어야죠... 가게가 다 타버렸어요! (직전 반응: {lastInGameDialogue})";
                    }
                    return "사장님! 전화기로 112에 신고했어야죠... 우리 편의점이 잿더미가 되어버렸어요!";

                default:
                    return !string.IsNullOrWhiteSpace(lastInGameDialogue)
                        ? lastInGameDialogue
                        : "그동안 수고 많으셨습니다, 사장님.";
            }
        }

        // =========================================================================
        // Environment Snapshot / Restore & Helpers
        // =========================================================================

        private void CaptureEnvironmentSnapshot()
        {
            savedEnv = new SavedEnvironmentState
            {
                Valid = true,
                AmbientMode = RenderSettings.ambientMode,
                AmbientLight = RenderSettings.ambientLight,
                AmbientSkyColor = RenderSettings.ambientSkyColor,
                AmbientEquatorColor = RenderSettings.ambientEquatorColor,
                AmbientGroundColor = RenderSettings.ambientGroundColor,
                AmbientIntensity = RenderSettings.ambientIntensity,
                ReflectionIntensity = RenderSettings.reflectionIntensity,
                Fog = RenderSettings.fog,
                FogMode = RenderSettings.fogMode,
                FogColor = RenderSettings.fogColor,
                FogDensity = RenderSettings.fogDensity,
                DirectionalLights = new List<SavedLightState>(),
                IndoorLights = new List<SavedLightState>(),
                HiddenSceneObjects = new List<GameObject>(),
                HiddenRenderers = new List<Renderer>(),
                ModifiedRendererMaterials = new List<SavedRendererMaterials>()
            };

            savedEnv.TimeEnv = FindAnyObjectByType<TimeEnvironmentController>();
            if (savedEnv.TimeEnv != null)
            {
                savedEnv.TimeEnvWasEnabled = savedEnv.TimeEnv.enabled;
                savedEnv.RainWasEnabled = savedEnv.TimeEnv.IsRain;
                savedEnv.TimeEnv.IsRain = false;
                savedEnv.TimeEnv.enabled = false;
            }

            savedEnv.PopController = FindAnyObjectByType<NpcPopulationController>();
            if (savedEnv.PopController != null)
            {
                savedEnv.PopControllerWasEnabled = savedEnv.PopController.enabled;
                savedEnv.PopController.enabled = false;
            }

            Light[] allLights = FindObjectsByType<Light>(FindObjectsInactive.Exclude);
            for (int i = 0; i < allLights.Length; i++)
            {
                Light l = allLights[i];
                if (l == null) continue;
                if (l.type == LightType.Directional)
                {
                    savedEnv.DirectionalLights.Add(new SavedLightState
                    {
                        Light = l,
                        Rotation = l.transform.rotation,
                        Color = l.color,
                        Intensity = l.intensity,
                        Shadows = l.shadows
                    });
                }
            }

            GameObject mapRoot = GameObject.Find("ConvenienceStore_Map");
            if (mapRoot != null)
            {
                Light[] mapLights = mapRoot.GetComponentsInChildren<Light>(true);
                for (int i = 0; i < mapLights.Length; i++)
                {
                    Light l = mapLights[i];
                    if (l == null || l.type == LightType.Directional) continue;
                    savedEnv.IndoorLights.Add(new SavedLightState
                    {
                        Light = l,
                        Rotation = l.transform.rotation,
                        Color = l.color,
                        Intensity = l.intensity,
                        Shadows = l.shadows
                    });
                }
            }

            string[] hideNames =
            {
                "Lobby_HeroCharacter",
                "Demo_Employee_NPC",
                "Clouds and stars overlay",
                "PF_EmployeeWorldStatusUI",
                "EmployeeWorldStatusUI",
                "FF_EmployeeWorldStatusUI"
            };
            HashSet<GameObject> hiddenSet = new HashSet<GameObject>();
            for (int i = 0; i < hideNames.Length; i++)
            {
                GameObject go = GameObject.Find(hideNames[i]);
                if (go != null && go.activeSelf && hiddenSet.Add(go))
                {
                    go.SetActive(false);
                    savedEnv.HiddenSceneObjects.Add(go);
                }
            }

            // 씬에 존재하는 모든 알바 머리 위 상태 표기 UI(김민수 · 대기/휴식 등)를 엔딩 중 확실히 숨김
            EmployeeWorldStatusPresenter[] worldStatuses = FindObjectsByType<EmployeeWorldStatusPresenter>(FindObjectsInactive.Exclude);
            for (int i = 0; i < worldStatuses.Length; i++)
            {
                if (worldStatuses[i] == null) continue;
                GameObject go = worldStatuses[i].gameObject;
                if (go.activeSelf && hiddenSet.Add(go))
                {
                    go.SetActive(false);
                    savedEnv.HiddenSceneObjects.Add(go);
                }
            }

            // 플레이어 1인칭 리그의 시각적 메쉬만 일시 숨겨 매장 내부 컷신에 겹치지 않도록 함 (카메라/커서 제어는 유지)
            GameObject playerRigObj = GameObject.Find("PlayerRig");
            if (playerRigObj != null)
            {
                Renderer[] rigRenderers = playerRigObj.GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < rigRenderers.Length; i++)
                {
                    if (rigRenderers[i] != null && rigRenderers[i].enabled)
                    {
                        rigRenderers[i].enabled = false;
                        savedEnv.HiddenRenderers.Add(rigRenderers[i]);
                    }
                }
            }

            // 실제 씬의 손님/알바 NPC가 폭발·화재 시네마틱 안을 돌아다니지 않도록 일시 숨김
            NpcCharacterAnimation[] activeCustomers = FindObjectsByType<NpcCharacterAnimation>(FindObjectsInactive.Exclude);
            for (int i = 0; i < activeCustomers.Length; i++)
            {
                if (activeCustomers[i] == null) continue;
                GameObject go = activeCustomers[i].gameObject;
                if (go.activeSelf && hiddenSet.Add(go))
                {
                    go.SetActive(false);
                    savedEnv.HiddenSceneObjects.Add(go);
                }
            }

            NpcEmployeeAnimation[] activeEmployees = FindObjectsByType<NpcEmployeeAnimation>(FindObjectsInactive.Exclude);
            for (int i = 0; i < activeEmployees.Length; i++)
            {
                if (activeEmployees[i] == null) continue;
                GameObject go = activeEmployees[i].gameObject;
                if (go.activeSelf && hiddenSet.Add(go))
                {
                    go.SetActive(false);
                    savedEnv.HiddenSceneObjects.Add(go);
                }
            }

            GameObject exterior = FindObjectIncludingInactive("Lobby_ExteriorStage")
                ?? FindObjectIncludingInactive("Store_LobbyExterior");
            if (exterior != null)
            {
                savedEnv.LobbyExteriorObj = exterior;
                savedEnv.LobbyExteriorWasInactive = !exterior.activeSelf;
            }

            GameObject roofSign = ResolveRoofSignObject();
            if (roofSign != null)
            {
                savedEnv.RoofSignObj = roofSign;
                savedEnv.RoofSignWasInactive = !roofSign.activeSelf;
            }
        }

        private GameObject ResolveRoofSignObject()
        {
            if (savedEnv.RoofSignObj != null)
            {
                return savedEnv.RoofSignObj;
            }

            if (savedEnv.LobbyExteriorObj != null)
            {
                Transform child = savedEnv.LobbyExteriorObj.transform.Find("Storefront_RoofSign");
                if (child != null)
                {
                    return child.gameObject;
                }
            }

            return FindObjectIncludingInactive("Storefront_RoofSign");
        }

        private void RestoreEnvironmentSnapshot()
        {
            if (!savedEnv.Valid) return;

            RenderSettings.ambientMode = savedEnv.AmbientMode;
            RenderSettings.ambientLight = savedEnv.AmbientLight;
            RenderSettings.ambientSkyColor = savedEnv.AmbientSkyColor;
            RenderSettings.ambientEquatorColor = savedEnv.AmbientEquatorColor;
            RenderSettings.ambientGroundColor = savedEnv.AmbientGroundColor;
            RenderSettings.ambientIntensity = savedEnv.AmbientIntensity;
            RenderSettings.reflectionIntensity = savedEnv.ReflectionIntensity;
            RenderSettings.fog = savedEnv.Fog;
            RenderSettings.fogMode = savedEnv.FogMode;
            RenderSettings.fogColor = savedEnv.FogColor;
            RenderSettings.fogDensity = savedEnv.FogDensity;

            if (savedEnv.DirectionalLights != null)
            {
                for (int i = 0; i < savedEnv.DirectionalLights.Count; i++)
                {
                    SavedLightState s = savedEnv.DirectionalLights[i];
                    if (s.Light == null) continue;
                    s.Light.transform.rotation = s.Rotation;
                    s.Light.color = s.Color;
                    s.Light.intensity = s.Intensity;
                    s.Light.shadows = s.Shadows;
                }
            }

            if (savedEnv.IndoorLights != null)
            {
                for (int i = 0; i < savedEnv.IndoorLights.Count; i++)
                {
                    SavedLightState s = savedEnv.IndoorLights[i];
                    if (s.Light == null) continue;
                    s.Light.intensity = s.Intensity;
                }
            }

            if (savedEnv.ModifiedRendererMaterials != null)
            {
                for (int i = 0; i < savedEnv.ModifiedRendererMaterials.Count; i++)
                {
                    SavedRendererMaterials entry = savedEnv.ModifiedRendererMaterials[i];
                    if (entry.Renderer != null && entry.SharedMaterials != null)
                    {
                        entry.Renderer.sharedMaterials = entry.SharedMaterials;
                    }
                }
            }

            if (savedEnv.HiddenSceneObjects != null)
            {
                for (int i = 0; i < savedEnv.HiddenSceneObjects.Count; i++)
                {
                    if (savedEnv.HiddenSceneObjects[i] != null)
                    {
                        savedEnv.HiddenSceneObjects[i].SetActive(true);
                    }
                }
            }

            if (savedEnv.HiddenRenderers != null)
            {
                for (int i = 0; i < savedEnv.HiddenRenderers.Count; i++)
                {
                    if (savedEnv.HiddenRenderers[i] != null)
                    {
                        savedEnv.HiddenRenderers[i].enabled = true;
                    }
                }
            }

            if (savedEnv.RoofSignObj != null)
            {
                savedEnv.RoofSignObj.SetActive(!savedEnv.RoofSignWasInactive);
            }

            if (savedEnv.LobbyExteriorObj != null && savedEnv.LobbyExteriorWasInactive)
            {
                savedEnv.LobbyExteriorObj.SetActive(false);
            }

            if (savedEnv.PopController != null)
            {
                savedEnv.PopController.enabled = savedEnv.PopControllerWasEnabled;
            }

            if (savedEnv.TimeEnv != null)
            {
                savedEnv.TimeEnv.enabled = savedEnv.TimeEnvWasEnabled;
                savedEnv.TimeEnv.IsRain = savedEnv.RainWasEnabled;
            }

            savedEnv.Valid = false;
        }

        private void EnsureExteriorVisible()
        {
            if (savedEnv.LobbyExteriorObj != null && !savedEnv.LobbyExteriorObj.activeSelf)
            {
                savedEnv.LobbyExteriorObj.SetActive(true);
            }
        }

        private void SetSceneDirectionalLights(Vector3 euler, Color color, float intensity, LightShadows shadows)
        {
            if (savedEnv.DirectionalLights == null) return;
            for (int i = 0; i < savedEnv.DirectionalLights.Count; i++)
            {
                Light l = savedEnv.DirectionalLights[i].Light;
                if (l == null) continue;
                l.transform.eulerAngles = euler;
                l.color = color;
                l.intensity = intensity;
                l.shadows = shadows;
            }
        }

        private void DimStoreIndoorLights(float multiplier)
        {
            if (savedEnv.IndoorLights == null) return;
            for (int i = 0; i < savedEnv.IndoorLights.Count; i++)
            {
                SavedLightState s = savedEnv.IndoorLights[i];
                if (s.Light != null)
                {
                    s.Light.intensity = s.Intensity * multiplier;
                }
            }
        }

        private void CreateEndingCamera()
        {
            GameObject camObj = new GameObject("EndingCinematicCamera");
            camObj.transform.SetParent(stageRoot.transform, false);
            endingCamera = camObj.AddComponent<Camera>();
            endingCamera.tag = "MainCamera";
            endingCamera.depth = 25f;
            endingCamera.fieldOfView = 46f;
            endingCamera.nearClipPlane = 0.08f;
            endingCamera.farClipPlane = 220f;
            endingCamera.clearFlags = CameraClearFlags.Skybox;

            // 활성 AudioListener가 없으면 엔딩 카메라에 임시 리스너 부착
            AudioListener[] listeners = FindObjectsByType<AudioListener>(FindObjectsInactive.Exclude);
            bool anyEnabled = false;
            for (int i = 0; i < listeners.Length; i++)
            {
                if (listeners[i] != null && listeners[i].enabled)
                {
                    anyEnabled = true;
                    break;
                }
            }
            if (!anyEnabled)
            {
                camObj.AddComponent<AudioListener>();
            }
        }

        private void CachePyroPrefabs()
        {
            if (prefabWallOfFire == null) prefabWallOfFire = Resources.Load<GameObject>(WallOfFireResourcePath);
            if (prefabSmallFires == null) prefabSmallFires = Resources.Load<GameObject>(SmallFiresResourcePath);
            if (prefabCampFire == null) prefabCampFire = Resources.Load<GameObject>(CampFireResourcePath);
            if (prefabFireExplosion == null) prefabFireExplosion = Resources.Load<GameObject>(FireExplosionResourcePath);
            if (prefabFlamestrike == null) prefabFlamestrike = Resources.Load<GameObject>(FlamestrikeResourcePath);
        }

        private void SpawnPyroTransient(GameObject prefab, Vector3 worldPos, Vector3 euler, float scale)
        {
            if (prefab == null || stageRoot == null) return;
            GameObject inst = Instantiate(prefab, worldPos, Quaternion.Euler(euler), stageRoot.transform);
            inst.transform.localScale = Vector3.one * scale;
            Light[] lights = inst.GetComponentsInChildren<Light>(true);
            for (int i = 0; i < lights.Length; i++)
            {
                if (lights[i] != null && lights[i].type == LightType.Point)
                {
                    lights[i].shadows = LightShadows.None;
                }
            }
            spawnedTransientEffects.Add(inst);
        }

        private void ClearSpawnedTransientEffects()
        {
            for (int i = 0; i < spawnedTransientEffects.Count; i++)
            {
                if (spawnedTransientEffects[i] != null)
                {
                    Destroy(spawnedTransientEffects[i]);
                }
            }
            spawnedTransientEffects.Clear();
        }

        private float ResolveOutdoorGroundSurfaceY(Vector3 worldPos, float fallbackY)
        {
            float bestY = float.MinValue;

            // 1. 도로·인도 등 씬 메쉬 렌더러의 실제 상판 높이 검사 (Road_Asphalt는 콜라이더가 없으므로 렌더러 바운드 우선 확인)
            Renderer[] allRenderers = FindObjectsByType<Renderer>(FindObjectsInactive.Exclude);
            for (int i = 0; i < allRenderers.Length; i++)
            {
                Renderer r = allRenderers[i];
                if (r == null || !r.enabled) continue;
                if (stageRoot != null && r.transform.IsChildOf(stageRoot.transform)) continue;

                string n = r.gameObject.name;
                bool isRoadOrSidewalk =
                    n.IndexOf("Road_Asphalt", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Sidewalk", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Ground", StringComparison.OrdinalIgnoreCase) >= 0;
                if (!isRoadOrSidewalk) continue;

                Bounds b = r.bounds;
                if (worldPos.x >= b.min.x && worldPos.x <= b.max.x &&
                    worldPos.z >= b.min.z && worldPos.z <= b.max.z &&
                    b.max.y >= -0.50f && b.max.y <= 0.35f)
                {
                    if (b.max.y > bestY) bestY = b.max.y;
                }
            }

            // 2. 씬 콜라이더 레이캐스트 보강
            RaycastHit[] hits = Physics.RaycastAll(new Vector3(worldPos.x, 3.0f, worldPos.z), Vector3.down, 6.0f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < hits.Length; i++)
            {
                Transform hitTr = hits[i].transform;
                if (hitTr == null) continue;
                if (stageRoot != null && hitTr.IsChildOf(stageRoot.transform)) continue;
                float hy = hits[i].point.y;
                if (hy >= -0.50f && hy <= 0.35f && hy > bestY)
                {
                    bestY = hy;
                }
            }

            return bestY > float.MinValue * 0.5f ? bestY : fallbackY;
        }

        private static StoreLayoutInfo ResolveStoreLayout()
        {
            StoreLayoutInfo info = new StoreLayoutInfo
            {
                FloorBounds = new Bounds(new Vector3(0f, -0.12f, 0f), new Vector3(17.0f, 0.24f, 11.0f)),
                DoorX = 5.45f,
                SidewalkTopY = 0f
            };

            GameObject mapRoot = GameObject.Find("ConvenienceStore_Map");
            if (mapRoot != null)
            {
                Transform floorTr = mapRoot.transform.Find("Architecture/Floor");
                Renderer floorRend = floorTr != null ? floorTr.GetComponent<Renderer>() : null;
                if (floorRend != null) info.FloorBounds = floorRend.bounds;

                Transform doorTr = mapRoot.transform.Find("Storefront/Door_Threshold");
                if (doorTr != null) info.DoorX = doorTr.position.x;

                Transform sidewalkTr = mapRoot.transform.Find("Outdoor_View/Sidewalk");
                Renderer swRend = sidewalkTr != null ? sidewalkTr.GetComponent<Renderer>() : null;
                if (swRend != null) info.SidewalkTopY = Mathf.Clamp(swRend.bounds.max.y, -0.08f, 0.12f);
            }

            info.StoreCenterX = info.FloorBounds.center.x;
            info.StoreWidth = info.FloorBounds.size.x;
            info.FrontZ = info.FloorBounds.max.z;
            return info;
        }

        private static GameObject FindSceneCakeTemplate()
        {
            GameObject sellable = GameObject.Find("Store_RealSellableItems");
            if (sellable == null) return null;
            Transform snackGroup = sellable.transform.Find("Snack_Items");
            if (snackGroup == null) return null;
            for (int i = 0; i < snackGroup.childCount; i++)
            {
                Transform c = snackGroup.GetChild(i);
                if (c != null && c.name.IndexOf("Cake", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return c.gameObject;
                }
            }
            return null;
        }

        private static GameObject FindObjectIncludingInactive(string targetName)
        {
            Transform[] all = FindObjectsByType<Transform>(FindObjectsInactive.Include);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != null && all[i].name == targetName)
                {
                    return all[i].gameObject;
                }
            }
            return null;
        }

        private static void SpawnNormalizedModel(
            GameObject sourceAsset,
            Transform parent,
            Vector3 worldGroundPos,
            float rotY,
            float targetWidthX,
            bool checkFlatOrientation,
            out float finalHeight,
            Material overrideMat)
        {
            finalHeight = 0f;
            if (sourceAsset == null) return;

            GameObject wrapper = new GameObject(sourceAsset.name + "_Inst");
            wrapper.transform.SetParent(parent, false);
            wrapper.transform.position = worldGroundPos;
            wrapper.transform.rotation = Quaternion.identity;

            GameObject inst = Instantiate(sourceAsset, wrapper.transform, false);
            inst.SetActive(true);
            inst.transform.localPosition = Vector3.zero;
            inst.transform.localScale = Vector3.one;

            Collider[] cols = inst.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cols.Length; i++) Destroy(cols[i]);

            if (overrideMat != null)
            {
                Renderer[] rends = inst.GetComponentsInChildren<Renderer>(true);
                for (int r = 0; r < rends.Length; r++)
                {
                    Material[] arr = new Material[rends[r].sharedMaterials.Length];
                    for (int m = 0; m < arr.Length; m++) arr[m] = overrideMat;
                    rends[r].sharedMaterials = arr;
                }
            }

            Bounds b = CalculateWorldBounds(inst);
            if (checkFlatOrientation && b.size.y > Mathf.Max(b.size.x, b.size.z) * 0.78f)
            {
                inst.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f) * inst.transform.localRotation;
                b = CalculateWorldBounds(inst);
            }

            float maxHoriz = Mathf.Max(b.size.x, b.size.z);
            if (maxHoriz > 0.0001f)
            {
                float s = targetWidthX / maxHoriz;
                inst.transform.localScale = Vector3.one * s;
            }

            Bounds scaledB = CalculateWorldBounds(inst);
            finalHeight = scaledB.size.y;
            inst.transform.position += new Vector3(
                wrapper.transform.position.x - scaledB.center.x,
                wrapper.transform.position.y - scaledB.min.y,
                wrapper.transform.position.z - scaledB.center.z);
            wrapper.transform.eulerAngles = new Vector3(0f, rotY, 0f);
        }

        private static Bounds CalculateWorldBounds(GameObject go)
        {
            Renderer[] rends = go.GetComponentsInChildren<Renderer>(true);
            if (rends.Length == 0) return new Bounds(go.transform.position, Vector3.zero);
            Bounds b = rends[0].bounds;
            for (int i = 1; i < rends.Length; i++) b.Encapsulate(rends[i].bounds);
            return b;
        }

        // =========================================================================
        // Procedural Materials, Textures & Primitive Builders
        // =========================================================================

        private static Shader ResolveUrpLitShader()
        {
            return Shader.Find("Universal Render Pipeline/Lit")
                   ?? Shader.Find("Standard")
                   ?? Shader.Find("Sprites/Default");
        }

        private Material CreateRuntimeMat(Shader shader, Color baseColor, float metallic, float smoothness, Color? emission = null)
        {
            Material m = new Material(shader);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", baseColor);
            if (m.HasProperty("_Color")) m.SetColor("_Color", baseColor);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
            if (emission.HasValue && m.HasProperty("_EmissionColor"))
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", emission.Value);
            }
            createdRuntimeAssets.Add(m);
            return m;
        }

        private Texture2D CreateProceduralMarbleTexture()
        {
            const int sz = 256;
            Texture2D tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat };
            Color baseMarble = new Color(0.97f, 0.96f, 0.93f, 1f);
            Color veinCol = new Color(0.86f, 0.80f, 0.66f, 1f);
            Color seamCol = new Color(0.83f, 0.78f, 0.68f, 1f);
            Color[] pixels = new Color[sz * sz];

            for (int y = 0; y < sz; y++)
            {
                float v = y / (float)sz;
                for (int x = 0; x < sz; x++)
                {
                    float u = x / (float)sz;
                    float n1 = Mathf.PerlinNoise(u * 4.5f + 1.3f, v * 4.5f + 2.1f);
                    float n2 = Mathf.PerlinNoise(u * 12f + 5.7f, v * 12f + 3.4f);
                    float vein = Mathf.Abs(Mathf.Sin((u * 3.0f + v * 2.0f + n1 * 1.8f) * Mathf.PI));
                    float goldVein = Mathf.Pow(1f - vein, 10f);
                    bool seam = (x % 128 < 2 || y % 128 < 2);
                    Color c = Color.Lerp(baseMarble, veinCol, goldVein * 0.55f + (n2 - 0.5f) * 0.05f);
                    if (seam) c = seamCol;
                    pixels[y * sz + x] = c;
                }
            }
            tex.SetPixels(pixels);
            tex.Apply();
            createdRuntimeAssets.Add(tex);
            return tex;
        }

        private Texture2D CreateProceduralGreenBillTopTexture()
        {
            const int w = 256;
            const int h = 128;
            Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat };
            Color paperLight = new Color(0.64f, 0.85f, 0.56f, 1f);
            Color paperMid = new Color(0.36f, 0.66f, 0.34f, 1f);
            Color inkDark = new Color(0.11f, 0.34f, 0.14f, 1f);
            Color creamHi = new Color(0.84f, 0.94f, 0.78f, 1f);
            Color[] pixels = new Color[w * h];

            for (int y = 0; y < h; y++)
            {
                float v = y / (float)h;
                for (int x = 0; x < w; x++)
                {
                    float u = x / (float)w;
                    float guilloche = Mathf.Sin((u * 40f + v * 20f) * Mathf.PI) * 0.5f + 0.5f;
                    Color c = Color.Lerp(paperLight, paperMid, 0.28f + guilloche * 0.16f);

                    bool outer = (x < 9 || x >= w - 9 || y < 8 || y >= h - 8);
                    bool inner = (x >= 13 && x < 17 || x >= w - 17 && x < w - 13 || y >= 12 && y < 16 || y >= h - 16 && y < h - 12)
                                 && (x >= 13 && x < w - 13 && y >= 12 && y < h - 12);
                    if (outer || inner) c = inkDark;

                    float dx = (u - 0.5f) * 2.0f;
                    float dy = (v - 0.5f) * 2.0f;
                    float oval = (dx * dx) / (0.28f * 0.28f) + (dy * dy) / (0.62f * 0.62f);
                    if (oval < 1.0f)
                    {
                        c = oval > 0.76f ? inkDark : Color.Lerp(creamHi, paperLight, 0.45f);
                        float headD = ((u - 0.5f) * (u - 0.5f)) / (0.045f * 0.045f) + ((v - 0.55f) * (v - 0.55f)) / (0.14f * 0.14f);
                        float bodyD = ((u - 0.5f) * (u - 0.5f)) / (0.09f * 0.09f) + ((v - 0.30f) * (v - 0.30f)) / (0.14f * 0.14f);
                        if (headD < 1.0f || bodyD < 1.0f) c = Color.Lerp(inkDark, paperMid, 0.35f);
                    }

                    pixels[y * w + x] = c;
                }
            }
            tex.SetPixels(pixels);
            tex.Apply();
            createdRuntimeAssets.Add(tex);
            return tex;
        }

        private Texture2D CreateProceduralGreenBillSideTexture()
        {
            const int sz = 128;
            Texture2D tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat };
            Color lightEdge = new Color(0.76f, 0.90f, 0.70f, 1f);
            Color midEdge = new Color(0.40f, 0.68f, 0.36f, 1f);
            Color darkEdge = new Color(0.18f, 0.42f, 0.18f, 1f);
            Color[] pixels = new Color[sz * sz];

            for (int y = 0; y < sz; y++)
            {
                int stripe = y % 4;
                Color rowCol = stripe == 0 ? darkEdge : (stripe == 1 ? midEdge : lightEdge);
                for (int x = 0; x < sz; x++)
                {
                    bool colGap = x % 64 < 2;
                    float grain = Mathf.PerlinNoise(x * 0.2f, y * 0.45f) * 0.08f;
                    pixels[y * sz + x] = colGap
                        ? darkEdge
                        : new Color(Mathf.Clamp01(rowCol.r - grain), Mathf.Clamp01(rowCol.g - grain), Mathf.Clamp01(rowCol.b - grain), 1f);
                }
            }
            tex.SetPixels(pixels);
            tex.Apply();
            createdRuntimeAssets.Add(tex);
            return tex;
        }

        private static GameObject MakeGroup(string name, Transform parent)
        {
            GameObject g = new GameObject(name);
            g.transform.SetParent(parent, false);
            return g;
        }

        private static GameObject MakeBox(string name, Transform parent, Vector3 localPos, Vector3 scale, Material mat)
        {
            GameObject g = GameObject.CreatePrimitive(PrimitiveType.Cube);
            g.name = name;
            Collider c = g.GetComponent<Collider>();
            if (c != null) Destroy(c);
            g.transform.SetParent(parent, false);
            g.transform.localPosition = localPos;
            g.transform.localScale = scale;
            g.GetComponent<Renderer>().sharedMaterial = mat;
            return g;
        }

        private static GameObject MakeCyl(string name, Transform parent, Vector3 localPos, Vector3 scale, Material mat)
        {
            GameObject g = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            g.name = name;
            Collider c = g.GetComponent<Collider>();
            if (c != null) Destroy(c);
            g.transform.SetParent(parent, false);
            g.transform.localPosition = localPos;
            g.transform.localScale = scale;
            g.GetComponent<Renderer>().sharedMaterial = mat;
            return g;
        }

        private static GameObject MakeSphere(string name, Transform parent, Vector3 localPos, Vector3 scale, Material mat)
        {
            GameObject g = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            g.name = name;
            Collider c = g.GetComponent<Collider>();
            if (c != null) Destroy(c);
            g.transform.SetParent(parent, false);
            g.transform.localPosition = localPos;
            g.transform.localScale = scale;
            g.GetComponent<Renderer>().sharedMaterial = mat;
            return g;
        }

        private static Light CreateLocalPointLight(Transform parent, string name, Vector3 localPos, Color col, float range, float intensity)
        {
            GameObject obj = new GameObject(name);
            obj.transform.SetParent(parent, false);
            obj.transform.localPosition = localPos;
            Light l = obj.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = col;
            l.range = range;
            l.intensity = intensity;
            l.shadows = LightShadows.None;
            return l;
        }

        private static Light CreateWorldPointLight(Transform parent, string name, Vector3 worldPos, Color col, float range, float intensity)
        {
            GameObject obj = new GameObject(name);
            obj.transform.SetParent(parent, false);
            obj.transform.position = worldPos;
            Light l = obj.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = col;
            l.range = range;
            l.intensity = intensity;
            l.shadows = LightShadows.None;
            return l;
        }

        private static Font ResolveUiFont()
        {
            Text existing = FindAnyObjectByType<Text>();
            if (existing != null && existing.font != null) return existing.font;
            return Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }

        private static GameObject CreateUiPanel(string name, Transform parent, Color color)
        {
            GameObject obj = new GameObject(name, typeof(RectTransform), typeof(Image));
            obj.transform.SetParent(parent, false);
            Image img = obj.GetComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
            return obj;
        }

        private static Text CreateUiLabel(string name, Transform parent, Font font, string text, int fontSize, Color color, TextAnchor align)
        {
            GameObject obj = new GameObject(name, typeof(RectTransform), typeof(Text));
            obj.transform.SetParent(parent, false);
            Text txt = obj.GetComponent<Text>();
            txt.font = font;
            txt.text = text;
            txt.fontSize = fontSize;
            txt.color = color;
            txt.alignment = align;
            txt.raycastTarget = false;
            return txt;
        }

        private static Button CreateUiButton(Transform parent, Font font, string label, Vector2 topRightPos, Vector2 size, Color bgColor, Action onClick)
        {
            GameObject btnObj = new GameObject("Btn_" + label, typeof(RectTransform), typeof(Image), typeof(Button));
            btnObj.transform.SetParent(parent, false);
            RectTransform rt = btnObj.GetComponent<RectTransform>();
            SetAnchored(rt, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), topRightPos, size);

            Image img = btnObj.GetComponent<Image>();
            img.color = bgColor;

            Button btn = btnObj.GetComponent<Button>();
            btn.targetGraphic = img;
            Navigation nav = btn.navigation;
            nav.mode = Navigation.Mode.None;
            btn.navigation = nav;
            if (onClick != null) btn.onClick.AddListener(() => onClick());

            Text txt = CreateUiLabel("Label", btnObj.transform, font, label, 18, Color.white, TextAnchor.MiddleCenter);
            StretchRect(txt.rectTransform, 6f, 2f, -6f, -2f);
            return btn;
        }

        private static void SetAnchored(RectTransform rt, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 pos, Vector2 size)
        {
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.pivot = pivot;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
        }

        private static void StretchRect(RectTransform rt, float left, float bottom, float right, float top)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(right, top);
        }
    }

    /// <summary>
    /// 화재 엔딩에서 불타는 편의점 앞에 무릎 꿇고 얼굴을 감싼 채 오열하는 플레이어 포즈 드라이버.
    /// 별도 애니메이션 클립 없이도 어떤 Humanoid 리그에서나 본 로컬 축 방향과 무관하게
    /// 월드 공간 FromToRotation으로 자연스러운 무릎 꿇기 + 어깨 들썩임 오열 모션을 연출한다.
    /// </summary>
    internal sealed class KneelingCryingPoseDriver : MonoBehaviour
    {
        private Animator animator;
        private float groundY;
        private Transform fallbackUpper;
        private Quaternion fallbackUpperBaseRot = Quaternion.identity;

        private Transform hips;
        private Transform leftUpperLeg;
        private Transform leftLowerLeg;
        private Transform leftFoot;
        private Transform rightUpperLeg;
        private Transform rightLowerLeg;
        private Transform rightFoot;
        private Transform spine;
        private Transform chest;
        private Transform neck;
        private Transform head;
        private Transform leftUpperArm;
        private Transform leftLowerArm;
        private Transform leftHand;
        private Transform rightUpperArm;
        private Transform rightLowerArm;
        private Transform rightHand;

        public void Configure(Animator targetAnimator, float targetGroundY)
        {
            animator = targetAnimator;
            groundY = targetGroundY;
            if (animator == null) return;

            hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            leftUpperLeg = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
            leftLowerLeg = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
            leftFoot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
            rightUpperLeg = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
            rightLowerLeg = animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
            rightFoot = animator.GetBoneTransform(HumanBodyBones.RightFoot);
            spine = animator.GetBoneTransform(HumanBodyBones.Spine);
            chest = animator.GetBoneTransform(HumanBodyBones.Chest);
            neck = animator.GetBoneTransform(HumanBodyBones.Neck);
            head = animator.GetBoneTransform(HumanBodyBones.Head);
            leftUpperArm = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            leftLowerArm = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            leftHand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
            rightUpperArm = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            rightLowerArm = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
            rightHand = animator.GetBoneTransform(HumanBodyBones.RightHand);
        }

        public void ConfigureFallback(Transform upperBodyPivot)
        {
            fallbackUpper = upperBodyPivot;
            if (fallbackUpper != null)
            {
                fallbackUpperBaseRot = fallbackUpper.localRotation;
            }
        }

        private void LateUpdate()
        {
            float t = UnityEngine.Time.unscaledTime;
            float sob = Mathf.Sin(t * 7.2f);
            float sobSlow = Mathf.Sin(t * 3.6f + 0.7f);

            if (animator == null)
            {
                if (fallbackUpper != null)
                {
                    fallbackUpper.localRotation = fallbackUpperBaseRot * Quaternion.Euler(sob * 4.5f, sobSlow * 3.5f, 0f);
                }
                return;
            }

            Vector3 fwd = transform.forward;
            Vector3 right = transform.right;
            Vector3 up = transform.up;

            // 0. Idle 포즈의 좌우 골반 기울기를 수평으로 정렬해 양쪽 무릎 높이가 똑같이 맞춰지도록 보정
            if (hips != null && leftUpperLeg != null && rightUpperLeg != null)
            {
                Vector3 hipLine = rightUpperLeg.position - leftUpperLeg.position;
                if (hipLine.sqrMagnitude > 0.0001f)
                {
                    Vector3 flatHipLine = Vector3.ProjectOnPlane(hipLine, up);
                    if (flatHipLine.sqrMagnitude > 0.0001f)
                    {
                        Quaternion levelDelta = Quaternion.FromToRotation(hipLine.normalized, flatHipLine.normalized);
                        hips.rotation = levelDelta * hips.rotation;
                    }
                }
            }

            // 1. 양 허벅지를 수직 하방으로 대칭 정렬하고 종아리는 바닥과 나란히 뒤로 접어 양 무릎·정강이가 지면에 평평히 닿도록 구성
            AimBone(leftUpperLeg, leftLowerLeg, (-up * 0.97f + fwd * 0.16f - right * 0.06f).normalized);
            AimBone(rightUpperLeg, rightLowerLeg, (-up * 0.97f + fwd * 0.16f + right * 0.06f).normalized);
            AimBone(leftLowerLeg, leftFoot, (-fwd * 0.99f + up * 0.04f - right * 0.04f).normalized);
            AimBone(rightLowerLeg, rightFoot, (-fwd * 0.99f + up * 0.04f + right * 0.04f).normalized);

            // 2. 양 무릎 및 발등이 실제 지면(groundY + 무릎 반경 0.055m)에 정확히 닿도록 루트 높이 스냅
            if (leftLowerLeg != null && rightLowerLeg != null)
            {
                float lowestContactY = Mathf.Min(leftLowerLeg.position.y, rightLowerLeg.position.y);
                if (leftFoot != null) lowestContactY = Mathf.Min(lowestContactY, leftFoot.position.y);
                if (rightFoot != null) lowestContactY = Mathf.Min(lowestContactY, rightFoot.position.y);

                float targetContactY = groundY + 0.055f;
                float dy = targetContactY - lowestContactY;
                if (Mathf.Abs(dy) < 2.2f)
                {
                    transform.position += Vector3.up * dy;
                }
            }

            // 3. 상체를 앞으로 숙이고 어깨가 들썩이며 흐느끼는 움직임
            if (spine != null)
            {
                spine.rotation = Quaternion.AngleAxis(24f + sob * 3.0f, right) * spine.rotation;
            }
            if (chest != null)
            {
                chest.rotation = Quaternion.AngleAxis(18f + sobSlow * 2.4f, right) * chest.rotation;
            }

            // 4. 고개를 떨구고 좌우로 미세하게 흔들며 울음 표현
            Transform headTarget = head != null ? head : neck;
            if (headTarget != null)
            {
                float shakeYaw = Mathf.Sin(t * 4.6f) * 5.0f;
                headTarget.rotation = Quaternion.AngleAxis(shakeYaw, up) *
                                      Quaternion.AngleAxis(26f + sob * 3.2f, right) *
                                      headTarget.rotation;
            }

            // 5. 양팔을 올려 두 손으로 얼굴을 감싸 쥠
            Vector3 faceCenter = headTarget != null
                ? headTarget.position + fwd * 0.14f - up * 0.02f + up * (sob * 0.012f)
                : transform.position + up * 0.85f + fwd * 0.28f;

            AimBone(leftUpperArm, leftLowerArm, (fwd * 0.78f - up * 0.44f - right * 0.26f).normalized);
            AimBone(rightUpperArm, rightLowerArm, (fwd * 0.78f - up * 0.44f + right * 0.26f).normalized);

            if (leftLowerArm != null && leftHand != null)
            {
                Vector3 leftFaceTarget = faceCenter - right * 0.075f;
                AimBone(leftLowerArm, leftHand, (leftFaceTarget - leftLowerArm.position).normalized);
            }
            if (rightLowerArm != null && rightHand != null)
            {
                Vector3 rightFaceTarget = faceCenter + right * 0.075f;
                AimBone(rightLowerArm, rightHand, (rightFaceTarget - rightLowerArm.position).normalized);
            }
        }

        private static void AimBone(Transform bone, Transform child, Vector3 desiredWorldDir)
        {
            if (bone == null || child == null || desiredWorldDir.sqrMagnitude < 0.0001f) return;
            Vector3 currentDir = child.position - bone.position;
            if (currentDir.sqrMagnitude < 0.00001f) return;
            Quaternion delta = Quaternion.FromToRotation(currentDir.normalized, desiredWorldDir.normalized);
            bone.rotation = delta * bone.rotation;
        }
    }
}
