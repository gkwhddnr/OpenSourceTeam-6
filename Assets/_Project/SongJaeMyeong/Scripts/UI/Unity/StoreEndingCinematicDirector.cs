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
            public float OriginalSmoothness;
            public bool HasSmoothness;
            public float CharSpeedScale;
        }

        private struct SavedEnvironmentState
        {
            public bool Valid;
            public AmbientMode AmbientMode;
            public Color AmbientSkyColor;
            public Color AmbientEquatorColor;
            public Color AmbientGroundColor;
            public float AmbientIntensity;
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
            public List<SavedRendererMaterials> ModifiedRendererMaterials;
            public bool LobbyExteriorWasInactive;
            public GameObject LobbyExteriorObj;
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

        // Billionaire shot presets (relative to BillionaireRoomOrigin)
        private Vector3 bWideStart;
        private Vector3 bWideEnd;
        private Vector3 bLookTarget;
        private Vector3 bLowAnglePos;
        private Vector3 bCloseUpPos;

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
        private bool arsonistFleeing;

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
        private Coroutine bombSequenceCoroutine;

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
            Func<bool> reportVisibleProvider)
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

            // 진행 중이던 일차 이벤트(비·침수·오염·도둑·방화범 등) 정리
            StoreDailyEventsController dailyEvents = FindAnyObjectByType<StoreDailyEventsController>();
            dailyEvents?.ClearAllActiveEvents(restoreRainAndCustomers: false);

            CaptureEnvironmentSnapshot();
            CachePyroPrefabs();

            stageRoot = new GameObject($"EndingCinematicStage_{activeEndingType}");
            CreateEndingCamera();

            switch (activeEndingType)
            {
                case StoreEndingType.NormalEnding1_SuccessLowStress:
                    BuildBillionairePenthouseStage();
                    break;

                case StoreEndingType.BadEnding2_StressOverflow:
                    BuildBombTerrorStage();
                    break;

                case StoreEndingType.BadEnding3_Arsonist:
                    BuildArsonFireStage();
                    break;
            }

            string initialQuote = BuildFallbackEndingReactionQuote(activeEndingType, persona, lastInGameEmployeeDialogue);
            BuildCinematicLetterboxHud(persona, initialQuote);
            RequestLiveAiEndingReaction(activeEndingType, persona, endingStress);
        }

        public void StopAndRestore()
        {
            CancelLiveAiEndingDialogue();

            if (bombSequenceCoroutine != null)
            {
                StopCoroutine(bombSequenceCoroutine);
                bombSequenceCoroutine = null;
            }

            ClearSpawnedTransientEffects();
            RestoreCollapsedBombBuilding();
            arsonCharMaterials.Clear();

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
            arsonFlickerLights = Array.Empty<Light>();
            arsonistRoot = null;
            arsonistAnim = null;
            arsonistFleeing = false;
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
            switch (activeEndingType)
            {
                case StoreEndingType.NormalEnding1_SuccessLowStress:
                    UpdateBillionaireCamera(dt);
                    break;

                case StoreEndingType.BadEnding2_StressOverflow:
                    UpdateBombTerror(dt);
                    break;

                case StoreEndingType.BadEnding3_Arsonist:
                    UpdateArsonFire(dt);
                    break;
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
                RestartBombSequence();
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
            Material matSunglass = CreateRuntimeMat(urpLit, new Color(0.05f, 0.05f, 0.07f, 1f), 0.6f, 0.92f);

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

            // 2. 황금 의자 2개 (사장님 & 알바생) + 축하 테이블
            Transform thronesGroup = MakeGroup("02_GoldenThrones", roomRoot).transform;
            BuildGoldenThrone(thronesGroup, "GoldenThrone_Player", new Vector3(-1.20f, daisTopY, 1.45f), 165f, matGold24K, matVelvetRed);
            BuildGoldenThrone(thronesGroup, "GoldenThrone_Employee", new Vector3(1.20f, daisTopY, 1.45f), 195f, matGold24K, matVelvetRed);
            BuildCelebrationTable(thronesGroup, new Vector3(0f, daisTopY, 1.25f), matGold24K, matMarbleWhite);

            // 3. 실제 프로젝트 캐릭터(man_casual 사장님 & man_paramedic 알바생) 황금 의자 착석 배치 (폴백 지원)
            Transform charGroup = MakeGroup("03_Characters", roomRoot).transform;
            SpawnBillionaireSeatedCharacter(charGroup, "Seated_Player", new Vector3(-1.20f, daisTopY, 1.45f), 165f, isEmployee: false, matGold24K, matSunglass, urpLit);
            SpawnBillionaireSeatedCharacter(charGroup, "Seated_Employee", new Vector3(1.20f, daisTopY, 1.45f), 195f, isEmployee: true, matGold24K, matSunglass, urpLit);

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

            // 7. 카메라 샷 좌표 설정
            bWideStart = BillionaireRoomOrigin + new Vector3(-2.4f, 1.35f, -4.6f);
            bWideEnd = BillionaireRoomOrigin + new Vector3(2.4f, 2.35f, -4.4f);
            bLookTarget = BillionaireRoomOrigin + new Vector3(0f, 1.25f, 1.25f);
            bLowAnglePos = BillionaireRoomOrigin + new Vector3(0.0f, 0.72f, -3.55f);
            bCloseUpPos = BillionaireRoomOrigin + new Vector3(0.0f, 1.65f, -1.65f);

            endingCamera.clearFlags = CameraClearFlags.SolidColor;
            endingCamera.backgroundColor = new Color(0.95f, 0.92f, 0.84f, 1f);
            endingCamera.fieldOfView = 44f;
            endingCamera.transform.position = bWideStart;
            endingCamera.transform.LookAt(bLookTarget);
        }

        private void UpdateBillionaireCamera(float dt)
        {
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
                    targetPos = BillionaireRoomOrigin + new Vector3(0f, 2.25f, -4.85f);
                    targetLook = BillionaireRoomOrigin + new Vector3(0f, 1.20f, 1.25f);
                }
                else if (manualShotIndex == 2)
                {
                    targetPos = bLowAnglePos;
                    targetLook = BillionaireRoomOrigin + new Vector3(0f, 1.35f, 1.30f);
                }
                else if (manualShotIndex == 3)
                {
                    targetPos = bCloseUpPos;
                    targetLook = BillionaireRoomOrigin + new Vector3(0f, 1.38f, 1.35f);
                }

                endingCamera.transform.position = Vector3.Lerp(endingCamera.transform.position, targetPos, dt * 4.5f);
                Quaternion targetRot = Quaternion.LookRotation((targetLook - endingCamera.transform.position).normalized, Vector3.up);
                endingCamera.transform.rotation = Quaternion.Slerp(endingCamera.transform.rotation, targetRot, dt * 4.5f);
            }
        }

        // =========================================================================
        // 2. 알바 폭주 엔딩: 시한폭탄 테러 대폭발 (BadEnding2_StressOverflow)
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

            // 5. 폭발 섬광 라이트
            bombFlashLight = CreateWorldPointLight(stageRoot.transform, "Light_ExplosionFlash", new Vector3(cx + 1.5f, 2.6f, frontZ + 2.0f), new Color(1.0f, 0.62f, 0.22f), 28f, 0f);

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
            if (bombPartTimerAnim != null) bombPartTimerAnim.Show(NpcAnimationState.Idle);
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

            // Phase 1: 시한폭탄 빨간 LED 가속 점멸 + 기폭 직전 알바생 기폭장치 들어올림
            while (t < countdownSeconds)
            {
                t += Time.unscaledDeltaTime;
                float progress = t / countdownSeconds;
                if (bombBlinkLight != null)
                {
                    float freq = Mathf.Lerp(4f, 22f, progress);
                    bombBlinkLight.intensity = Mathf.Sin(t * freq * Mathf.PI) > 0f ? 6.5f : 0.2f;
                }

                if (progress > 0.76f)
                {
                    if (bombDetonatorArm != null)
                    {
                        float lift = Mathf.InverseLerp(0.76f, 1.0f, progress);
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

            // Phase 2: 기폭!! 연쇄 대폭발 + 편의점 건물 붕괴!
            bombDetonated = true;
            bombWalkingAway = true;
            bombPostBlastElapsed = 0f;
            if (bombPropObj != null) bombPropObj.SetActive(false);
            if (bombPartTimerAnim != null) bombPartTimerAnim.Show(NpcAnimationState.Walk);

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

            // 알바생이 폭발 직후 화면 우측 앞쪽으로 걸어나가 시야에서 완전히 사라짐
            if (bombWalkingAway && !bombPartTimerExited && bombPartTimerRoot != null)
            {
                Quaternion walkRot = Quaternion.LookRotation(bombWalkExitDir, Vector3.up);
                bombPartTimerRoot.rotation = Quaternion.Slerp(bombPartTimerRoot.rotation, walkRot, dt * 5.0f);
                bombPartTimerRoot.position += bombWalkExitDir * (2.35f * dt);
                if (bombPartTimerAnim != null)
                {
                    bombPartTimerAnim.Show(NpcAnimationState.Walk);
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
            if (savedEnv.LobbyExteriorObj != null)
            {
                Transform roofSign = savedEnv.LobbyExteriorObj.transform.Find("Storefront_RoofSign");
                if (roofSign != null && roofSign.gameObject.activeSelf)
                {
                    roofSign.gameObject.SetActive(false);
                    bombCollapsedSceneObjects.Add(roofSign.gameObject);
                }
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
            arsonistFleeing = false;
            arsonistStartPos = new Vector3(cx - 2.1f, groundY, frontZ + 3.45f);
            arsonistEscapeDir = new Vector3(-0.82f, 0f, 0.57f).normalized;
            Vector3 arsonistLook = new Vector3(cx + 0.8f, groundY + 1.2f, frontZ);
            SpawnArsonistCharacterForEnding(stageRoot.transform, arsonistStartPos, arsonistLook, matMetal, matFlameGlow, urpLit, out arsonistRoot, out arsonistAnim);
            BuildRedGasolineCanister(stageRoot.transform, arsonistStartPos + new Vector3(0.85f, 0f, -0.45f), 25f, matGasRed, matMetal, matHazardYellow);

            // 불타는 편의점 앞에서 무릎 꿇고 얼굴을 감싼 채 오열하는 사장님(플레이어)
            Vector3 playerKneelPos = new Vector3(cx + 1.45f, groundY, frontZ + 4.30f);
            Vector3 playerLookStore = new Vector3(cx + 0.4f, groundY + 1.4f, frontZ);
            SpawnKneelingCryingPlayerForArson(stageRoot.transform, playerKneelPos, playerLookStore, groundY, urpLit);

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

        private void UpdateArsonFire(float dt)
        {
            arsonSceneElapsed += dt;

            for (int i = 0; i < arsonFlickerLights.Length; i++)
            {
                Light l = arsonFlickerLights[i];
                if (l == null) continue;
                float n = Mathf.PerlinNoise(Time.unscaledTime * 7.5f + i * 13.7f, i * 3.1f);
                l.intensity = 7.5f + (n - 0.5f) * 2f * 2.6f;
            }

            // 방화범: 0.9초간 불길을 지켜본 뒤 도로 좌측으로 전력 질주해 화면 밖으로 도망!
            if (arsonistRoot != null && arsonistRoot.gameObject.activeSelf)
            {
                if (!arsonistFleeing && arsonSceneElapsed >= 0.90f)
                {
                    arsonistFleeing = true;
                    if (arsonistAnim != null)
                    {
                        arsonistAnim.Show(arsonistAnim.CanShow(NpcAnimationState.Run)
                            ? NpcAnimationState.Run
                            : NpcAnimationState.Walk);
                    }
                }

                if (arsonistFleeing)
                {
                    Quaternion runRot = Quaternion.LookRotation(arsonistEscapeDir, Vector3.up);
                    arsonistRoot.rotation = Quaternion.Slerp(arsonistRoot.rotation, runRot, dt * 8.5f);
                    arsonistRoot.position += arsonistEscapeDir * (4.65f * dt);

                    if (Vector3.Distance(arsonistRoot.position, arsonistStartPos) > 22f)
                    {
                        arsonistRoot.gameObject.SetActive(false);
                    }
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
                        bool hasSmooth = clone.HasProperty("_Smoothness");
                        float origSmooth = hasSmooth ? clone.GetFloat("_Smoothness") : 0.3f;

                        arsonCharMaterials.Add(new CharredMaterialEntry
                        {
                            Material = clone,
                            OriginalColor = origCol,
                            UsesBaseColor = usesBaseColor,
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

        private void BuildGoldMountains(Transform roomRoot, float daisTopY, Material fallbackGoldMat)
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

        private void BuildGreenCashTowers(Transform roomRoot, float daisTopY, Shader urpLit)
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

        private void SpawnBillionaireSeatedCharacter(
            Transform parent,
            string name,
            Vector3 throneLocalPos,
            float rotY,
            bool isEmployee,
            Material matGold,
            Material matSunglass,
            Shader urpLit)
        {
            string[] prefNames = isEmployee
                ? new[] { "man_paramedic", "woman_paramedic", "man_casual" }
                : new[] { "man_casual", "man_business", "man_astronaut" };

            Quaternion throneRot = Quaternion.Euler(0f, rotY, 0f);
            Vector3 throneWorldBase = parent.TransformPoint(throneLocalPos);
            // 의자 등받이(z = -0.34)에 등이 닿고 무릎이 쿠션 앞쪽으로 자연스럽게 나오도록 전방 오프셋 적용
            Vector3 seatedWorldPos = throneWorldBase + (throneRot * Vector3.forward) * 0.16f;

            if (TrySpawnRosterCharacter(parent, name, seatedWorldPos, throneRot, prefNames, out GameObject root, out NpcCharacterAnimation anim, out Animator animator))
            {
                // 황금 의자 좌판 상단(y = +0.495)에 허벅지 하단이 깔끔하게 올라앉도록 착석 높이 보정 (얼굴 장식 없음!)
                if (anim != null && anim.CanShow(NpcAnimationState.Seated))
                {
                    anim.Show(NpcAnimationState.Seated);
                }
                if (animator != null)
                {
                    animator.Update(0.20f);
                    Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
                    if (hips != null)
                    {
                        // Hips 피벗은 골반 중심이므로 좌판 상단(+0.495)보다 약 +0.22m 위에 두어야 쿠션을 뚫지 않는다.
                        float targetHipsWorldY = throneWorldBase.y + 0.72f;
                        float dy = targetHipsWorldY - hips.position.y;
                        if (Mathf.Abs(dy) < 1.4f)
                        {
                            root.transform.position += Vector3.up * dy;
                        }
                    }

                    // 발이 단상 카펫 아래로 파묻히지 않도록 하한 보정
                    animator.Update(0.01f);
                    Transform footL = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
                    Transform footR = animator.GetBoneTransform(HumanBodyBones.RightFoot);
                    float lowestFootY = float.MaxValue;
                    if (footL != null) lowestFootY = Mathf.Min(lowestFootY, footL.position.y);
                    if (footR != null) lowestFootY = Mathf.Min(lowestFootY, footR.position.y);
                    float minAllowedFootY = throneWorldBase.y + 0.04f;
                    if (lowestFootY < minAllowedFootY && lowestFootY > throneWorldBase.y - 1.0f)
                    {
                        root.transform.position += Vector3.up * (minAllowedFootY - lowestFootY);
                    }
                }
                return;
            }

            // 폴백: 프리팹 로스터가 없는 단독 씬에서는 스타일라이즈드 착석 캐릭터 생성
            Material matSuit = CreateRuntimeMat(urpLit, new Color(0.14f, 0.17f, 0.24f, 1f), 0.05f, 0.32f);
            Material matSkin = CreateRuntimeMat(urpLit, new Color(0.96f, 0.81f, 0.68f, 1f), 0f, 0.28f);
            Material matHair = CreateRuntimeMat(urpLit, new Color(0.16f, 0.13f, 0.11f, 1f), 0f, 0.35f);
            Material matVest = CreateRuntimeMat(urpLit, new Color(0.18f, 0.56f, 0.86f, 1f), 0f, 0.30f);
            Material matShirt = CreateRuntimeMat(urpLit, new Color(0.96f, 0.97f, 0.99f, 1f), 0f, 0.22f);

            Transform ch = MakeGroup(name, parent).transform;
            ch.localPosition = throneLocalPos;
            ch.localEulerAngles = new Vector3(0f, rotY, 0f);
            Material torsoMat = isEmployee ? matVest : matSuit;
            Material armMat = isEmployee ? matShirt : matSuit;

            MakeBox("Pelvis", ch, new Vector3(0f, 0.66f, 0.04f), new Vector3(0.36f, 0.16f, 0.28f), matSuit);
            foreach (float side in new[] { -0.12f, 0.12f })
            {
                GameObject thigh = MakeCyl("Thigh", ch, new Vector3(side, 0.66f, 0.24f), new Vector3(0.13f, 0.20f, 0.13f), matSuit);
                thigh.transform.localEulerAngles = new Vector3(86f, side * 35f, 0f);
                GameObject shin = MakeCyl("Shin", ch, new Vector3(side * 1.15f, 0.34f, 0.42f), new Vector3(0.11f, 0.26f, 0.11f), matSuit);
                shin.transform.localEulerAngles = new Vector3(-8f, 0f, 0f);
                MakeBox("Shoe", ch, new Vector3(side * 1.15f, 0.05f, 0.48f), new Vector3(0.12f, 0.08f, 0.22f), matSunglass);
            }

            Transform upper = MakeGroup("UpperBody", ch).transform;
            upper.localPosition = new Vector3(0f, 0.74f, -0.02f);
            upper.localEulerAngles = new Vector3(-10f, 0f, 0f);
            MakeBox("Torso", upper, new Vector3(0f, 0.26f, 0f), new Vector3(0.40f, 0.48f, 0.24f), torsoMat);
            foreach (float side in new[] { -1f, 1f })
            {
                GameObject uArm = MakeCyl("UArm", upper, new Vector3(side * 0.29f, 0.28f, 0.02f), new Vector3(0.095f, 0.17f, 0.095f), armMat);
                uArm.transform.localEulerAngles = new Vector3(16f, 0f, side * 18f);
                GameObject fArm = MakeCyl("FArm", upper, new Vector3(side * 0.42f, 0.14f, 0.18f), new Vector3(0.085f, 0.16f, 0.085f), armMat);
                fArm.transform.localEulerAngles = new Vector3(86f, 0f, side * 6f);
                MakeSphere("Hand", upper, new Vector3(side * 0.44f, 0.13f, 0.34f), new Vector3(0.09f, 0.08f, 0.10f), matSkin);
            }

            Transform head = MakeGroup("Head", upper).transform;
            head.localPosition = new Vector3(0f, 0.69f, 0.01f);
            MakeSphere("Skull", head, Vector3.zero, new Vector3(0.26f, 0.28f, 0.26f), matSkin);
            MakeSphere("Hair", head, new Vector3(0f, 0.04f, -0.02f), new Vector3(0.27f, 0.24f, 0.27f), matHair);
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
            if (TrySpawnRosterCharacter(parent, "Ending_AngryEmployee", worldPos, Quaternion.identity,
                new[] { "man_paramedic", "woman_paramedic", "man_casual" },
                out GameObject rootObj, out anim, out Animator animator))
            {
                actorRoot = rootObj.transform;
                if (anim != null) anim.Show(NpcAnimationState.Idle);

                Transform rightHand = animator != null ? animator.GetBoneTransform(HumanBodyBones.RightHand) : null;
                if (rightHand != null)
                {
                    Transform det = MakeGroup("DetonatorProp", rightHand).transform;
                    det.localPosition = new Vector3(0f, 0.06f, 0.04f);
                    det.localRotation = Quaternion.identity;
                    MakeBox("DetonatorBody", det, Vector3.zero, new Vector3(0.08f, 0.14f, 0.06f), matMetal);
                    MakeCyl("DetonatorAntenna", det, new Vector3(0.02f, 0.11f, 0f), new Vector3(0.012f, 0.08f, 0.012f), matMetal);
                    MakeCyl("DetonatorButton", det, new Vector3(0f, 0.08f, 0f), new Vector3(0.045f, 0.025f, 0.045f), matLedGlow);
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
                new[] { "man_punk", "man_pirate", "woman_punk", "man_ninja" },
                out GameObject rootObj, out anim, out Animator animator))
            {
                actorRoot = rootObj.transform;
                if (anim != null) anim.Show(NpcAnimationState.Idle);
                Transform rightHand = animator != null ? animator.GetBoneTransform(HumanBodyBones.RightHand) : null;
                if (rightHand != null)
                {
                    MakeBox("Lighter", rightHand, new Vector3(0f, 0.05f, 0.03f), new Vector3(0.04f, 0.07f, 0.028f), matMetal);
                    MakeSphere("LighterFlame", rightHand, new Vector3(0f, 0.105f, 0.03f), new Vector3(0.045f, 0.075f, 0.045f), matFlameGlow);
                }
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

            if (TrySpawnRosterCharacter(parent, "Ending_Player_KneelingCrying", worldPos, rot,
                new[] { "man_casual", "man_astronaut", "man_business" },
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
            bombObj = MakeGroup("01_TimeBomb", parent);
            bombObj.transform.position = worldPos;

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

            ledLight = CreateWorldPointLight(bombObj.transform, "BombBlinkLight", worldPos + new Vector3(0f, 0.35f, 0.15f), Color.red, 5.5f, 5f);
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
            Transform can = MakeGroup("GasolineCanister", parent).transform;
            can.position = worldPos;
            can.eulerAngles = new Vector3(0f, rotY, 0f);

            MakeBox("Body", can, new Vector3(0f, 0.20f, 0f), new Vector3(0.28f, 0.36f, 0.16f), matRed);
            MakeBox("HazardStripe", can, new Vector3(0f, 0.20f, 0f), new Vector3(0.286f, 0.06f, 0.166f), matYellow);
            MakeBox("HandleTop", can, new Vector3(-0.04f, 0.42f, 0f), new Vector3(0.18f, 0.04f, 0.05f), matRed);
            MakeBox("HandlePost_L", can, new Vector3(-0.11f, 0.39f, 0f), new Vector3(0.04f, 0.05f, 0.05f), matRed);
            MakeBox("HandlePost_R", can, new Vector3(0.03f, 0.39f, 0f), new Vector3(0.04f, 0.05f, 0.05f), matRed);
            GameObject spout = MakeCyl("Spout", can, new Vector3(0.11f, 0.42f, 0f), new Vector3(0.04f, 0.08f, 0.04f), matMetal);
            spout.transform.localEulerAngles = new Vector3(0f, 0f, -24f);
        }

        // =========================================================================
        // Letterbox Cinematic Overlay HUD
        // =========================================================================

        private void BuildCinematicLetterboxHud(EmployeePersonaSetupData persona, string initialAiQuote)
        {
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
                : new Color(1.00f, 0.44f, 0.28f, 1f);

            string shortTitle = activeEndingType == StoreEndingType.NormalEnding1_SuccessLowStress
                ? "★  진엔딩  ·  억만장자 편의점 신화 달성!"
                : (activeEndingType == StoreEndingType.BadEnding2_StressOverflow
                    ? "폭발 엔딩  ·  알바생 스트레스 100 폭주 — 편의점 폭탄 테러"
                    : "화재 엔딩  ·  방화범 신고 실패 — 편의점 전소");

            hudTitleText = CreateUiLabel("TitleText", topBar.transform, uiFont, shortTitle, 30, accentColor, TextAnchor.MiddleCenter);
            StretchRect(hudTitleText.rectTransform, 48f, 8f, -48f, -14f);

            // 하단 시네마틱 레터박스 — 좌하단: 이름 / 입력한 성격 / AI 마지막 한마디, 우하단: 엔딩 리포트 + 메인 화면으로
            GameObject botBar = CreateUiPanel("BottomLetterbox", hudCanvasObj.transform, new Color(0.02f, 0.03f, 0.05f, 0.88f));
            RectTransform botRt = botBar.GetComponent<RectTransform>();
            botRt.anchorMin = new Vector2(0f, 0f);
            botRt.anchorMax = new Vector2(1f, 0f);
            botRt.pivot = new Vector2(0.5f, 0f);
            botRt.offsetMin = new Vector2(-32f, -12f);
            botRt.offsetMax = new Vector2(32f, 152f);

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

            hudAiQuoteText = CreateUiLabel(
                "AiQuoteText",
                botBar.transform,
                uiFont,
                $"AI 마지막 한마디 : \"{initialAiQuote}\"",
                20,
                new Color(0.68f, 0.94f, 1.00f, 1f),
                TextAnchor.MiddleLeft);
            hudAiQuoteText.horizontalOverflow = HorizontalWrapMode.Wrap;
            SetAnchored(hudAiQuoteText.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(68f, -88f), new Vector2(1280f, 44f));

            // 우측 하단: 짧은 카메라 안내 + [엔딩 리포트] & [메인 화면으로] 버튼만 배치
            string hintLine = activeEndingType == StoreEndingType.BadEnding2_StressOverflow
                ? "[1/2/3] 시점 · [Space] 정지 · [R] 재폭파"
                : "[1/2/3] 시점 전환 · [Space] 자동/수동";
            hudHintText = CreateUiLabel("HintText", botBar.transform, uiFont, hintLine, 14, new Color(0.66f, 0.75f, 0.85f, 0.85f), TextAnchor.MiddleRight);
            SetAnchored(hudHintText.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-68f, -16f), new Vector2(440f, 24f));

            Button reportBtn = CreateUiButton(botBar.transform, uiFont, "엔딩 리포트", new Vector2(-286f, -52f), new Vector2(176f, 54f), new Color(0.20f, 0.36f, 0.56f, 1f), () => onToggleReportCallback?.Invoke());
            hudToggleReportBtnLabel = reportBtn.GetComponentInChildren<Text>(true);

            CreateUiButton(botBar.transform, uiFont, "메인 화면으로", new Vector2(-68f, -52f), new Vector2(200f, 54f), new Color(0.46f, 0.24f, 0.28f, 1f), () => onReturnLobbyCallback?.Invoke());

            RefreshHudVisibility();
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
                AmbientSkyColor = RenderSettings.ambientSkyColor,
                AmbientEquatorColor = RenderSettings.ambientEquatorColor,
                AmbientGroundColor = RenderSettings.ambientGroundColor,
                AmbientIntensity = RenderSettings.ambientIntensity,
                Fog = RenderSettings.fog,
                FogMode = RenderSettings.fogMode,
                FogColor = RenderSettings.fogColor,
                FogDensity = RenderSettings.fogDensity,
                DirectionalLights = new List<SavedLightState>(),
                IndoorLights = new List<SavedLightState>(),
                HiddenSceneObjects = new List<GameObject>(),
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

            string[] hideNames = { "Lobby_HeroCharacter", "Demo_Employee_NPC", "Clouds and stars overlay" };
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

            GameObject exterior = FindObjectIncludingInactive("Store_LobbyExterior");
            if (exterior != null)
            {
                savedEnv.LobbyExteriorObj = exterior;
                savedEnv.LobbyExteriorWasInactive = !exterior.activeSelf;
            }
        }

        private void RestoreEnvironmentSnapshot()
        {
            if (!savedEnv.Valid) return;

            RenderSettings.ambientMode = savedEnv.AmbientMode;
            RenderSettings.ambientSkyColor = savedEnv.AmbientSkyColor;
            RenderSettings.ambientEquatorColor = savedEnv.AmbientEquatorColor;
            RenderSettings.ambientGroundColor = savedEnv.AmbientGroundColor;
            RenderSettings.ambientIntensity = savedEnv.AmbientIntensity;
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

            // 1. 양 허벅지를 수직 하방으로 세우고 종아리를 뒤로 접어 무릎 꿇은 자세 구성
            AimBone(leftUpperLeg, leftLowerLeg, (-up * 0.96f + fwd * 0.22f - right * 0.08f).normalized);
            AimBone(rightUpperLeg, rightLowerLeg, (-up * 0.96f + fwd * 0.22f + right * 0.08f).normalized);
            AimBone(leftLowerLeg, leftFoot, (-fwd * 0.94f - up * 0.28f - right * 0.05f).normalized);
            AimBone(rightLowerLeg, rightFoot, (-fwd * 0.94f - up * 0.28f + right * 0.05f).normalized);

            // 2. 양 무릎이 보도블록 바닥(groundY + 0.06m)에 정확히 닿도록 루트 높이 스냅
            if (leftLowerLeg != null && rightLowerLeg != null)
            {
                float minKneeY = Mathf.Min(leftLowerLeg.position.y, rightLowerLeg.position.y);
                float targetKneeY = groundY + 0.06f;
                float dy = targetKneeY - minKneeY;
                if (Mathf.Abs(dy) < 1.8f)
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
