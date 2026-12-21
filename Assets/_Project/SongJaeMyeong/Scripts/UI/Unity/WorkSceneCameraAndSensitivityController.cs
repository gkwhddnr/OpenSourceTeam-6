using System;
using System.Collections.Generic;
using System.Reflection;
using OpenSourceTeam6.Customers.Unity;
using OpenSourceTeam6.Movement.Unity;
using OpenSourceTeam6.Time.Unity;
using OpenSourceTeam6.UI.Core;
using UnityEngine;
using UnityEngine.AI;

namespace OpenSourceTeam6.UI.Unity
{
    using Camera = UnityEngine.Camera;
    /// <summary>
    /// 1) 로비·채용·정산·엔딩 화면에서는 제3자 조망 카메라(LobbyOverviewCamera)를 사용하고,
    ///    영업 시작(InGame) 시 1인칭 플레이어 카메라(PlayerRig)로 매끄럽게 전환한다.
    /// 2) 환경 설정의 마우스 감도 슬라이더(0.2x~3.0x)를 플레이어 MovementProfile 런타임 복제본에 실시간 반영한다.
    /// 3) 일차 시작 시 플레이어를 설명서 앞으로 초기화하고 시점을 설명서에 맞춘다.
    /// </summary>
    [DefaultExecutionOrder(-60)]
    public sealed class WorkSceneCameraAndSensitivityController : MonoBehaviour
    {
        private static readonly FieldInfo RigProfileField =
            typeof(PlayerRigController).GetField("profile", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo ProfileSensitivityField =
            typeof(MovementProfile).GetField("lookSensitivity", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo RigLookField =
            typeof(PlayerRigController).GetField("look", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo RigVerticalVelocityField =
            typeof(PlayerRigController).GetField("verticalVelocity", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo RigEyePivotField =
            typeof(PlayerRigController).GetField("eyePivot", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo RigCameraPresenterField =
            typeof(PlayerRigController).GetField("cameraPresenter", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly MethodInfo PresenterPresentMethod =
            RigCameraPresenterField?.FieldType.GetMethod("Present", BindingFlags.Instance | BindingFlags.Public);
        private static readonly MethodInfo PresenterApplyMethod =
            RigCameraPresenterField?.FieldType.GetMethod("Apply", BindingFlags.Instance | BindingFlags.Public);

        private static readonly Vector3 DefaultManualPosition = new Vector3(-5.30f, 1.042f, -2.42f);
        private const float DefaultPlayerBehindCounterZ = -3.08f;
        private const float DefaultEyeHeight = 1.6f;
        private const string PlayerAstronautPrefabPath =
            "Assets/ThirdParty/polyperfect/Low Poly Animated People/- Prefabs/man_astronaut.prefab";
        private const string StoreCharacterControllerPath =
            "Assets/_Project/HaJongUk/Assets/CharacterAnimation/HJU_StoreCharacter.controller";
        private const string PlayerFootstepsTileResourcePath = "Audio/SFX_FootstepsOnTile";

        [SerializeField] private StoreUiSessionController uiController;
        [SerializeField] private PlayerRigController playerRig;
        [SerializeField] private Camera playerFirstPersonCamera;
        [SerializeField] private Camera lobbyOverviewCamera;
        [SerializeField] private Renderer playerVisualRenderer;
        [SerializeField] private GameObject lobbyHeroCharacterRoot;
        [SerializeField] private TimeEnvironmentController timeEnvironment;
        [SerializeField] private Light sunLight;
        [SerializeField] private bool enableLobbyYawSway = false;
        [SerializeField] private float lobbyGentleYawSwayDegrees = 0.6f;
        [SerializeField] private float lobbySwaySpeed = 0.22f;

        private MovementProfile runtimeProfile;
        private float baseLookSensitivity = 0.12f;
        private bool hasInitializedCameraMode;
        private bool isUsingFirstPersonCamera;
        private bool isYieldedToEndingCinematic;
        private bool wasCursorLockedInGame;
        private Quaternion lobbyBaseRotation;
        private bool isSubscribedToUi;
        private IDisposable transitionInputLock;
        private Transform employeeTransform;
        private CharacterAppearance hiddenEmployeeAppearance;
        private readonly List<Renderer> hiddenEmployeeRenderers = new List<Renderer>();
        private Vector3 initialEmployeePosition;
        private Quaternion initialEmployeeRotation = Quaternion.identity;
        private bool hasCapturedEmployeeSpawn;
        private Renderer[] playerVisualRenderers = Array.Empty<Renderer>();
        private CharacterController playerCharacterController;
        private AudioSource playerFootstepSource;
        private AudioClip playerFootstepClip;
        private bool hasTriedLoadPlayerFootstepClip;
        private bool hasPlayedPlayerFootstepOnce;
        private Vector3 lastPlayerFootstepPos;
        private bool hasLastPlayerFootstepPos;
        private float footstepHoldTimer;

        private void Awake()
        {
            if (lobbyOverviewCamera != null)
            {
                lobbyBaseRotation = lobbyOverviewCamera.transform.rotation;
                EnableSmoothCameraAntiAliasing(lobbyOverviewCamera);
            }

            if (playerFirstPersonCamera != null)
            {
                EnableSmoothCameraAntiAliasing(playerFirstPersonCamera);
            }

            if (lobbyHeroCharacterRoot == null)
            {
                GameObject heroObj = GameObject.Find("Lobby_HeroCharacter");
                if (heroObj != null)
                {
                    lobbyHeroCharacterRoot = heroObj;
                }
            }

            PrepareRuntimeMovementProfile();
        }

        private void OnEnable()
        {
            if (uiController == null)
            {
                uiController = FindAnyObjectByType<StoreUiSessionController>();
            }

            BindUiEvents();
        }

        private void Start()
        {
            if (uiController == null)
            {
                uiController = FindAnyObjectByType<StoreUiSessionController>();
            }

            BindUiEvents();
            CaptureInitialEmployeeSpawn();
            if (playerRig == null)
            {
                playerRig = FindAnyObjectByType<PlayerRigController>();
            }
            EnsurePlayerAstronautVisual();
            ResetPlayerSpawnFacingManual();

            float savedMultiplier = uiController != null
                ? uiController.CurrentMouseSensitivityMultiplier
                : PlayerPrefs.GetFloat(SettingsPanelPresenter.MouseSensitivityPrefKey, 1.0f);
            ApplyMouseSensitivityMultiplier(savedMultiplier);

            ApplyCameraMode(useFirstPerson: uiController != null && uiController.CurrentMode == UiScreenMode.InGame, force: true);
        }

        private void OnDisable()
        {
            RestoreEmployeeVisuals();
            hasInitializedCameraMode = false;
            UnbindUiEvents();
            ReleaseTransitionInputLock();
            StopPlayerFootstepsImmediate();
        }

        private void BindUiEvents()
        {
            if (uiController == null || isSubscribedToUi)
            {
                return;
            }

            uiController.MouseSensitivityChanged += ApplyMouseSensitivityMultiplier;
            uiController.DayStarted += HandleDayStarted;
            isSubscribedToUi = true;
        }

        private void UnbindUiEvents()
        {
            if (uiController == null || !isSubscribedToUi)
            {
                return;
            }

            uiController.MouseSensitivityChanged -= ApplyMouseSensitivityMultiplier;
            uiController.DayStarted -= HandleDayStarted;
            isSubscribedToUi = false;
        }

        private void HandleDayStarted()
        {
            ResetPlayerSpawnFacingManual();
            ResetEmployeeSpawn();
        }

        private void ResetPlayerSpawnFacingManual()
        {
            if (playerRig == null)
            {
                playerRig = FindAnyObjectByType<PlayerRigController>();
                if (playerRig == null)
                {
                    return;
                }
            }

            GameObject manualObj = GameObject.Find("Counter_ManualCube");
            Vector3 manualBasePos = manualObj != null ? manualObj.transform.position : DefaultManualPosition;
            Vector3 manualLookTarget = manualObj != null && manualObj.TryGetComponent(out Collider manualCol)
                ? manualCol.bounds.center
                : manualBasePos + Vector3.up * 0.035f;

            Vector3 spawnPos = new Vector3(manualBasePos.x, 0f, DefaultPlayerBehindCounterZ);

            Transform eyePivot = RigEyePivotField?.GetValue(playerRig) as Transform;
            float eyeHeight = eyePivot != null && eyePivot.localPosition.y > 0.1f
                ? eyePivot.localPosition.y
                : DefaultEyeHeight;

            Vector3 eyePos = spawnPos + Vector3.up * eyeHeight;
            Vector3 toTarget = manualLookTarget - eyePos;
            float yawDegrees = Mathf.Atan2(toTarget.x, toTarget.z) * Mathf.Rad2Deg;
            if (yawDegrees < 0f)
            {
                yawDegrees += 360f;
            }

            float horizontalDist = Mathf.Sqrt(toTarget.x * toTarget.x + toTarget.z * toTarget.z);
            float pitchDegrees = Mathf.Clamp(
                Mathf.Atan2(-toTarget.y, Mathf.Max(0.001f, horizontalDist)) * Mathf.Rad2Deg,
                -80f,
                80f);

            CharacterController cc = playerRig.GetComponent<CharacterController>();
            bool wasCcEnabled = cc != null && cc.enabled;
            if (wasCcEnabled)
            {
                cc.enabled = false;
            }

            playerRig.transform.SetPositionAndRotation(spawnPos, Quaternion.Euler(0f, yawDegrees, 0f));

            if (wasCcEnabled)
            {
                cc.enabled = true;
            }

            RigVerticalVelocityField?.SetValue(playerRig, 0f);
            if (RigLookField != null)
            {
                object newLook = Activator.CreateInstance(RigLookField.FieldType, yawDegrees, pitchDegrees);
                RigLookField.SetValue(playerRig, newLook);

                object presenter = RigCameraPresenterField?.GetValue(playerRig);
                if (presenter != null)
                {
                    PresenterPresentMethod?.Invoke(presenter, new[] { newLook });
                    PresenterApplyMethod?.Invoke(presenter, null);
                }
            }

            if (eyePivot != null)
            {
                eyePivot.localRotation = Quaternion.Euler(pitchDegrees, 0f, 0f);
            }

            StopPlayerFootstepsImmediate();
        }

        private void CaptureInitialEmployeeSpawn()
        {
            if (hasCapturedEmployeeSpawn)
            {
                return;
            }

            if (employeeTransform == null)
            {
                GameObject empObj = GameObject.Find("Demo_Employee_NPC");
                if (empObj != null)
                {
                    employeeTransform = empObj.transform;
                }
            }

            if (employeeTransform == null)
            {
                return;
            }

            initialEmployeePosition = employeeTransform.position;
            initialEmployeeRotation = employeeTransform.rotation;
            hasCapturedEmployeeSpawn = true;
        }

        private void ResetEmployeeSpawn()
        {
            if (!hasCapturedEmployeeSpawn)
            {
                CaptureInitialEmployeeSpawn();
                return;
            }

            if (employeeTransform == null)
            {
                return;
            }

            if (employeeTransform.TryGetComponent(out NavMeshAgent agent) && agent.isActiveAndEnabled)
            {
                if (agent.isOnNavMesh)
                {
                    agent.ResetPath();
                }

                agent.velocity = Vector3.zero;
                Vector3 target = NavMesh.SamplePosition(initialEmployeePosition, out NavMeshHit hit, 2.0f, NavMesh.AllAreas)
                    ? hit.position
                    : initialEmployeePosition;
                if (!agent.Warp(target))
                {
                    employeeTransform.position = target;
                }

                employeeTransform.rotation = initialEmployeeRotation;
            }
            else
            {
                employeeTransform.SetPositionAndRotation(initialEmployeePosition, initialEmployeeRotation);
            }
        }

        private void OnDestroy()
        {
            StopPlayerFootstepsImmediate();
            ReleaseTransitionInputLock();
            if (runtimeProfile != null)
            {
                Destroy(runtimeProfile);
                runtimeProfile = null;
            }
        }

        private void Update()
        {
            if (uiController != null)
            {
                bool shouldLockTransitionInput = uiController.IsTransitionFading ||
                                                 uiController.IsOnboardingBlocking ||
                                                 StoreStartupLoadingWarmup.IsWarmingUp;
                SyncTransitionInputLock(shouldLockTransitionInput);

                bool shouldUseFirstPerson = uiController.CurrentMode == UiScreenMode.InGame;
                if (uiController.IsEndingCinematicPlaying)
                {
                    if (!isYieldedToEndingCinematic)
                    {
                        isYieldedToEndingCinematic = true;
                        if (lobbyOverviewCamera != null)
                        {
                            lobbyOverviewCamera.enabled = false;
                            lobbyOverviewCamera.tag = "Untagged";
                        }
                        if (playerFirstPersonCamera != null)
                        {
                            playerFirstPersonCamera.enabled = false;
                            playerFirstPersonCamera.tag = "Untagged";
                        }
                        StopPlayerFootstepsImmediate();
                    }
                    return;
                }

                if (isYieldedToEndingCinematic)
                {
                    isYieldedToEndingCinematic = false;
                    ApplyCameraMode(shouldUseFirstPerson, force: true);
                }
                else if (!hasInitializedCameraMode || shouldUseFirstPerson != isUsingFirstPersonCamera)
                {
                    ApplyCameraMode(shouldUseFirstPerson, force: false);
                }

#if UNITY_EDITOR
                DetectEditorEscapeUnlockForPause();
#endif
            }
            else
            {
                ReleaseTransitionInputLock();
            }

            if (!isUsingFirstPersonCamera && lobbyOverviewCamera != null)
            {
                if (enableLobbyYawSway && lobbyGentleYawSwayDegrees > 0.01f)
                {
                    float yawOffset = Mathf.Sin(UnityEngine.Time.unscaledTime * lobbySwaySpeed) * lobbyGentleYawSwayDegrees;
                    lobbyOverviewCamera.transform.rotation = lobbyBaseRotation * Quaternion.Euler(0f, yawOffset, 0f);
                }
                else
                {
                    lobbyOverviewCamera.transform.rotation = lobbyBaseRotation;
                }
            }

            UpdatePlayerFootstepAudio();
        }

        private void EnsurePlayerFootstepAudioReady()
        {
            if (!hasTriedLoadPlayerFootstepClip)
            {
                hasTriedLoadPlayerFootstepClip = true;
                playerFootstepClip = Resources.Load<AudioClip>(PlayerFootstepsTileResourcePath);
            }

            if (playerFootstepClip == null) return;

            if (playerFootstepSource == null)
            {
                GameObject srcObj = new GameObject("PlayerFootsteps_AudioSource");
                srcObj.transform.SetParent(transform, false);
                playerFootstepSource = srcObj.AddComponent<AudioSource>();
                playerFootstepSource.playOnAwake = false;
                playerFootstepSource.loop = true;
                playerFootstepSource.spatialBlend = 0f;
                playerFootstepSource.volume = 0f;
                playerFootstepSource.clip = playerFootstepClip;
            }
        }

        private void StopPlayerFootstepsImmediate()
        {
            hasLastPlayerFootstepPos = false;
            footstepHoldTimer = 0f;
            if (playerFootstepSource != null)
            {
                playerFootstepSource.volume = 0f;
                if (playerFootstepSource.isPlaying)
                {
                    playerFootstepSource.Stop();
                }
            }
        }

        private void UpdatePlayerFootstepAudio()
        {
            if (playerRig == null)
            {
                playerRig = FindAnyObjectByType<PlayerRigController>();
            }

            if (playerRig != null && playerCharacterController == null)
            {
                playerCharacterController = playerRig.GetComponent<CharacterController>();
            }

            bool isPlayableFirstPerson =
                isUsingFirstPersonCamera &&
                !isYieldedToEndingCinematic &&
                playerRig != null &&
                !StoreStartupLoadingWarmup.IsWarmingUp &&
                UnityEngine.Time.timeScale > 0.01f &&
                (uiController == null ||
                 (uiController.CurrentMode == UiScreenMode.InGame &&
                  !uiController.IsPauseMenuOpen &&
                  !uiController.IsSettingsOpen &&
                  !uiController.IsTransitionFading &&
                  !uiController.IsOnboardingBlocking &&
                  !uiController.IsCommandOverlayOpen &&
                  !uiController.IsExternalModalOpen));

            if (!isPlayableFirstPerson)
            {
                if (playerFootstepSource != null && playerFootstepSource.isPlaying)
                {
                    playerFootstepSource.volume = 0f;
                    playerFootstepSource.Pause();
                }
                hasLastPlayerFootstepPos = false;
                footstepHoldTimer = 0f;
                return;
            }

            float dt = UnityEngine.Time.deltaTime;
            Vector3 currentPos = playerRig.transform.position;
            if (!hasLastPlayerFootstepPos || dt <= 0.0001f)
            {
                lastPlayerFootstepPos = currentPos;
                hasLastPlayerFootstepPos = true;
                return;
            }

            Vector3 delta = currentPos - lastPlayerFootstepPos;
            lastPlayerFootstepPos = currentPos;
            delta.y = 0f;
            float horizontalSpeed = delta.magnitude / dt;

            // 순간이동(일차 초기화 등)이나 미세 떨림은 발소리에서 제외
            bool isGrounded = playerCharacterController == null || playerCharacterController.isGrounded;
            bool isWalkingNow = isGrounded && horizontalSpeed >= 0.45f && horizontalSpeed <= 14.0f;

            if (isWalkingNow)
            {
                footstepHoldTimer = 0.09f;
            }
            else if (footstepHoldTimer > 0f)
            {
                footstepHoldTimer = Mathf.Max(0f, footstepHoldTimer - dt);
            }

            bool shouldSound = footstepHoldTimer > 0f;
            if (shouldSound)
            {
                EnsurePlayerFootstepAudioReady();
            }

            if (playerFootstepSource == null || playerFootstepClip == null) return;

            float effectiveSfx = uiController != null && uiController.AudioPlayer != null
                ? Mathf.Clamp01(uiController.AudioPlayer.VolumeState.EffectiveSfxVolume)
                : 0.85f;
            float targetVolume = shouldSound ? 0.56f * effectiveSfx : 0f;

            if (shouldSound)
            {
                if (!playerFootstepSource.isPlaying)
                {
                    if (hasPlayedPlayerFootstepOnce && playerFootstepClip.length > 2.0f)
                    {
                        playerFootstepSource.time = UnityEngine.Random.Range(0f, playerFootstepClip.length - 1.5f);
                    }
                    else
                    {
                        playerFootstepSource.time = 0f;
                        hasPlayedPlayerFootstepOnce = true;
                    }
                    playerFootstepSource.Play();
                }

                float speedNorm = Mathf.InverseLerp(1.6f, 5.2f, horizontalSpeed);
                playerFootstepSource.pitch = Mathf.Lerp(0.95f, 1.18f, speedNorm);
                playerFootstepSource.volume = Mathf.MoveTowards(playerFootstepSource.volume, targetVolume, dt * 8.0f);
            }
            else if (playerFootstepSource.isPlaying)
            {
                playerFootstepSource.volume = Mathf.MoveTowards(playerFootstepSource.volume, 0f, dt * 12.0f);
                if (playerFootstepSource.volume <= 0.005f)
                {
                    playerFootstepSource.volume = 0f;
                    playerFootstepSource.Pause();
                }
            }
        }

        private static void EnableSmoothCameraAntiAliasing(Camera targetCamera)
        {
            if (targetCamera == null) return;

            Type urpCamDataType = Type.GetType(
                "UnityEngine.Rendering.Universal.UniversalAdditionalCameraData, Unity.RenderPipelines.Universal.Runtime");
            if (urpCamDataType == null) return;

            Component camData = targetCamera.GetComponent(urpCamDataType);
            if (camData == null) return;

            try
            {
                PropertyInfo aaProp = urpCamDataType.GetProperty("antialiasing", BindingFlags.Instance | BindingFlags.Public);
                if (aaProp != null && aaProp.CanRead && aaProp.CanWrite && aaProp.PropertyType.IsEnum)
                {
                    object currentMode = aaProp.GetValue(camData);
                    if (currentMode != null && string.Equals(currentMode.ToString(), "None", StringComparison.Ordinal))
                    {
                        object smaa = Enum.Parse(aaProp.PropertyType, "SubpixelMorphologicalAntiAliasing");
                        aaProp.SetValue(camData, smaa);
                    }
                }

                PropertyInfo qualityProp = urpCamDataType.GetProperty("antialiasingQuality", BindingFlags.Instance | BindingFlags.Public);
                if (qualityProp != null && qualityProp.CanWrite && qualityProp.PropertyType.IsEnum)
                {
                    object highQuality = Enum.Parse(qualityProp.PropertyType, "High");
                    qualityProp.SetValue(camData, highQuality);
                }
            }
            catch (Exception)
            {
            }
        }

        private void SyncTransitionInputLock(bool shouldLock)
        {
            if (shouldLock)
            {
                if (transitionInputLock == null && playerRig != null)
                {
                    ICursorLockGate gate = playerRig.GetComponent<ICursorLockGate>();
                    if (gate != null)
                    {
                        try
                        {
                            transitionInputLock = gate.AcquireLock("WorkSceneTransitionHold");
                        }
                        catch (InvalidOperationException)
                        {
                            transitionInputLock = null;
                        }
                    }
                }
            }
            else
            {
                ReleaseTransitionInputLock();
            }
        }

        private void ReleaseTransitionInputLock()
        {
            if (transitionInputLock == null) return;
            transitionInputLock.Dispose();
            transitionInputLock = null;
        }

#if UNITY_EDITOR
        /// <summary>
        /// Unity 에디터 Game 뷰에서는 마우스 커서가 Locked 상태일 때 첫 Esc 입력을 에디터가 가로채어
        /// 커서 잠금만 해제하고 InputSystem으로 전달하지 않는다.
        /// PlayerRigController(-50)보다 먼저(-60) 커서 잠금 해제를 감지해 즉시 일시정지를 열어준다.
        /// </summary>
        private void DetectEditorEscapeUnlockForPause()
        {
            if (uiController == null ||
                uiController.CurrentMode != UiScreenMode.InGame ||
                uiController.IsTransitionFading ||
                uiController.IsOnboardingBlocking ||
                StoreStartupLoadingWarmup.IsWarmingUp ||
                uiController.IsPauseMenuOpen ||
                uiController.IsSettingsOpen ||
                uiController.IsCommandOverlayOpen ||
                uiController.IsExternalModalOpen ||
                !Application.isFocused)
            {
                wasCursorLockedInGame = false;
                return;
            }

            if (Cursor.lockState == CursorLockMode.Locked)
            {
                wasCursorLockedInGame = true;
                return;
            }

            if (wasCursorLockedInGame && Cursor.lockState != CursorLockMode.Locked)
            {
                wasCursorLockedInGame = false;
                uiController.OpenPauseMenu();
            }
        }
#endif

        private void PrepareRuntimeMovementProfile()
        {
            if (playerRig == null || RigProfileField == null || ProfileSensitivityField == null)
            {
                return;
            }

            MovementProfile original = RigProfileField.GetValue(playerRig) as MovementProfile;
            if (original == null)
            {
                return;
            }

            baseLookSensitivity = Mathf.Max(0.01f, original.LookSensitivity);
            runtimeProfile = Instantiate(original);
            runtimeProfile.name = original.name + "_Runtime";
            RigProfileField.SetValue(playerRig, runtimeProfile);
        }

        public void ApplyMouseSensitivityMultiplier(float multiplier)
        {
            if (runtimeProfile == null || ProfileSensitivityField == null)
            {
                return;
            }

            float clampedMultiplier = Mathf.Clamp(
                multiplier,
                SettingsPanelPresenter.MinMouseSensitivity,
                SettingsPanelPresenter.MaxMouseSensitivity);
            float effectiveSensitivity = Mathf.Clamp(baseLookSensitivity * clampedMultiplier, 0.01f, 2.0f);
            ProfileSensitivityField.SetValue(runtimeProfile, effectiveSensitivity);
        }

        /// <summary>
        /// 3D 엔딩 컷신 종료 직전 호출되어 카메라 0개 공백 프레임("Display 1 No cameras rendering") 없이
        /// 현재 UI 모드에 맞는 메인/로비 카메라를 동기적으로 즉시 복원한다.
        /// </summary>
        public void SyncCameraModeImmediate()
        {
            isYieldedToEndingCinematic = false;
            bool shouldUseFirstPerson = uiController != null && uiController.CurrentMode == UiScreenMode.InGame;
            ApplyCameraMode(shouldUseFirstPerson, force: true);
        }

        // 로비의 착석 모델은 별도 캐릭터다. 영업 직원의 AI, 이동, 채용 미리보기는 계속 사용할 수 있어야 한다.
        private void HideEmployeeVisuals()
        {
            if (employeeTransform == null) return;
            if (hiddenEmployeeAppearance == null && employeeTransform.TryGetComponent(out hiddenEmployeeAppearance))
            {
                hiddenEmployeeAppearance.AppearanceChanged += HideEmployeeVisuals;
            }

            foreach (var renderer in employeeTransform.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer.forceRenderingOff) continue;
                renderer.forceRenderingOff = true;
                hiddenEmployeeRenderers.Add(renderer);
            }
        }

        private void RestoreEmployeeVisuals()
        {
            if (hiddenEmployeeAppearance != null)
            {
                hiddenEmployeeAppearance.AppearanceChanged -= HideEmployeeVisuals;
                hiddenEmployeeAppearance = null;
            }
            foreach (var renderer in hiddenEmployeeRenderers)
            {
                if (renderer != null) renderer.forceRenderingOff = false;
            }
            hiddenEmployeeRenderers.Clear();
        }

        private void ApplyCameraMode(bool useFirstPerson, bool force)
        {
            if (!force && hasInitializedCameraMode && isUsingFirstPersonCamera == useFirstPerson)
            {
                return;
            }

            hasInitializedCameraMode = true;
            isUsingFirstPersonCamera = useFirstPerson;
            EnsurePlayerAstronautVisual();
            if (useFirstPerson) RestoreEmployeeVisuals();
            else HideEmployeeVisuals();

            if (lobbyOverviewCamera != null)
            {
                lobbyOverviewCamera.enabled = !useFirstPerson;
                lobbyOverviewCamera.tag = useFirstPerson ? "Untagged" : "MainCamera";
            }

            if (playerFirstPersonCamera != null)
            {
                playerFirstPersonCamera.enabled = useFirstPerson;
                playerFirstPersonCamera.tag = useFirstPerson ? "MainCamera" : "Untagged";
            }

            bool hasCustomAppearance = playerRig != null && playerRig.GetComponent<CharacterAppearance>() != null;
            if (!hasCustomAppearance)
            {
                if (playerVisualRenderers != null && playerVisualRenderers.Length > 0)
                {
                    for (int i = 0; i < playerVisualRenderers.Length; i++)
                    {
                        if (playerVisualRenderers[i] != null)
                        {
                            playerVisualRenderers[i].enabled = !useFirstPerson;
                        }
                    }

                    if (playerVisualRenderer != null && playerVisualRenderer.gameObject.name == "PlayerVisualCapsule")
                    {
                        playerVisualRenderer.enabled = false;
                    }
                }
                else if (playerVisualRenderer != null)
                {
                    // 제3자 로비 카메라에서는 플레이어 모델을 보여주고, 1인칭 플레이 시에는 시야를 가리지 않도록 숨긴다.
                    playerVisualRenderer.enabled = !useFirstPerson;
                }
            }

            if (lobbyHeroCharacterRoot != null && lobbyHeroCharacterRoot.activeSelf != !useFirstPerson)
            {
                lobbyHeroCharacterRoot.SetActive(!useFirstPerson);
            }

            Camera activeCam = useFirstPerson ? playerFirstPersonCamera : lobbyOverviewCamera;
            if (activeCam != null && timeEnvironment != null)
            {
                Light targetSun = sunLight != null ? sunLight : RenderSettings.sun;
                if (targetSun != null)
                {
                    timeEnvironment.Configure(targetSun, activeCam);
                }
            }
        }

        private void EnsurePlayerAstronautVisual()
        {
            if (playerRig == null)
            {
                playerRig = FindAnyObjectByType<PlayerRigController>();
                if (playerRig == null)
                {
                    return;
                }
            }

            if (playerRig.GetComponent<CharacterAppearance>() != null)
            {
                Transform capsuleTrExisting = playerRig.transform.Find("PlayerVisualCapsule");
                if (capsuleTrExisting != null && capsuleTrExisting.gameObject.activeSelf)
                {
                    capsuleTrExisting.gameObject.SetActive(false);
                }

                Transform strayAstroTr = playerRig.transform.Find("PlayerVisualRoot");
                if (strayAstroTr != null && strayAstroTr.gameObject.activeSelf)
                {
                    strayAstroTr.gameObject.SetActive(false);
                }

                playerVisualRenderers = Array.Empty<Renderer>();
                return;
            }

            Transform capsuleTr = playerRig.transform.Find("PlayerVisualCapsule");
            if (capsuleTr != null)
            {
                Renderer capRend = capsuleTr.GetComponent<Renderer>();
                if (capRend != null) capRend.enabled = false;
                if (capsuleTr.gameObject.activeSelf) capsuleTr.gameObject.SetActive(false);
            }

            Transform visualRootTr = playerRig.transform.Find("PlayerVisualRoot");
#if UNITY_EDITOR
            if (visualRootTr == null)
            {
                GameObject astroPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(PlayerAstronautPrefabPath);
                if (astroPrefab != null)
                {
                    GameObject visualRootObj = new GameObject("PlayerVisualRoot");
                    visualRootObj.transform.SetParent(playerRig.transform, false);
                    visualRootObj.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
                    visualRootObj.transform.localScale = Vector3.one;
                    visualRootTr = visualRootObj.transform;

                    GameObject astroObj = Instantiate(astroPrefab, visualRootTr, false);
                    astroObj.name = astroPrefab.name;
                    astroObj.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
                    astroObj.transform.localScale = Vector3.one;

                    foreach (Behaviour b in astroObj.GetComponentsInChildren<Behaviour>(true))
                    {
                        if (b != null &&
                            (b is NavMeshAgent ||
                             b.GetType().Name.EndsWith("_WanderScript", StringComparison.Ordinal) ||
                             b.GetType().Name == "PolyMorpher"))
                        {
                            b.enabled = false;
                        }
                    }

                    foreach (Collider col in astroObj.GetComponentsInChildren<Collider>(true))
                    {
                        if (col != null) col.enabled = false;
                    }

                    foreach (Rigidbody rb in astroObj.GetComponentsInChildren<Rigidbody>(true))
                    {
                        if (rb != null) rb.isKinematic = true;
                    }

                    Animator anim = astroObj.GetComponentInChildren<Animator>(true);
                    RuntimeAnimatorController storeCtrl =
                        UnityEditor.AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(StoreCharacterControllerPath);
                    if (anim != null && storeCtrl != null)
                    {
                        anim.runtimeAnimatorController = storeCtrl;
                        anim.applyRootMotion = false;
                        anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                        anim.enabled = true;
                    }
                }
            }
#endif

            if (visualRootTr != null)
            {
                playerVisualRenderers = visualRootTr.GetComponentsInChildren<Renderer>(true);
            }
        }
    }
}
