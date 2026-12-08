using System;
using System.Reflection;
using OpenSourceTeam6.Customers.Unity;
using OpenSourceTeam6.Time.Unity;
using OpenSourceTeam6.UI.Core;
using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;

namespace OpenSourceTeam6.UI.Unity
{
    /// <summary>
    /// SJM_UI_Work 편의점 검증 씬에서 손님·보행자·알바 캡슐이 바로 이동할 수 있도록
    /// 실행 직전 런타임 NavMesh를 생성하고, UI 일시정지/일차와 손님 NPC 시스템을 동기화한다.
    /// </summary>
    [DefaultExecutionOrder(-10000)]
    [RequireComponent(typeof(NavMeshSurface))]
    public sealed class WorkSceneNavMeshBootstrap : MonoBehaviour
    {
        [SerializeField] private StoreUiSessionController uiController;
        [SerializeField] private NpcPopulationController npcPopulation;
        [SerializeField] private NavMeshAgent demoEmployeeAgent;

        private bool lastPauseState;
        private int lastDay = -1;
        private bool deferredToIntegratedNpcSession;

        private void Awake()
        {
            HideLegacyPrimitiveRegisters();
            EnsureLightingVariantStabilizer();

            NavMeshSurface surface = GetComponent<NavMeshSurface>();
            if (surface == null || !surface.enabled || !surface.gameObject.activeInHierarchy)
            {
                return;
            }

            surface.BuildNavMesh();
            if (surface.navMeshData != null)
            {
                surface.AddData();
            }

            EnsureDoubledCustomerPopulationAndQueueSlots();

            if (npcPopulation != null && (uiController == null || uiController.CurrentMode != UiScreenMode.InGame))
            {
                // NpcPopulationController.Update(order 0)가 IntegratedNpcSession.Update(order 100)보다 먼저
                // 1프레임 실행되어 로비 화면에 랜덤 손님/행인이 스폰된 채 얼어붙는 현상을 방지한다.
                npcPopulation.SetPaused(true);
                npcPopulation.SetCustomerTarget(0);
                npcPopulation.SetPedestrianTarget(0);
            }
        }

        private void EnsureDoubledCustomerPopulationAndQueueSlots()
        {
            if (npcPopulation == null)
            {
                npcPopulation = FindAnyObjectByType<NpcPopulationController>(FindObjectsInactive.Include);
            }
            if (npcPopulation == null) return;

            const int TargetQueueSlotCount = 8;
            Type npcType = typeof(NpcPopulationController);
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;

            FieldInfo queueSlotsField = npcType.GetField("queueSlots", flags);
            FieldInfo checkoutField = npcType.GetField("checkout", flags);
            FieldInfo dayPopulationsField = npcType.GetField("dayPopulations", flags);
            FieldInfo maxPopulationField = npcType.GetField("maxPopulation", flags);
            FieldInfo spawnIntervalField = npcType.GetField("spawnInterval", flags);

            Transform checkoutTr = checkoutField != null ? checkoutField.GetValue(npcPopulation) as Transform : null;
            Vector3 checkoutPos = checkoutTr != null ? checkoutTr.position : new Vector3(-6.20f, 0f, -1.55f);

            if (queueSlotsField != null)
            {
                Transform[] slots = new Transform[TargetQueueSlotCount];
                for (int i = 0; i < TargetQueueSlotCount; i++)
                {
                    string slotName = $"QueueSlot_{i}";
                    Transform slotTr = npcPopulation.transform.Find(slotName);
                    Vector3 desired = new Vector3(checkoutPos.x + 1.10f + i * 1.00f, 0f, checkoutPos.z);
                    if (slotTr == null)
                    {
                        GameObject slotObj = new GameObject(slotName);
                        slotObj.transform.SetParent(npcPopulation.transform, false);
                        slotTr = slotObj.transform;
                    }
                    slotTr.position = NavMesh.SamplePosition(desired, out NavMeshHit hit, 2.0f, NavMesh.AllAreas)
                        ? hit.position
                        : desired;
                    slots[i] = slotTr;
                }
                queueSlotsField.SetValue(npcPopulation, slots);
            }

            if (maxPopulationField != null)
            {
                maxPopulationField.SetValue(npcPopulation, TargetQueueSlotCount);
            }

            if (spawnIntervalField != null && spawnIntervalField.GetValue(npcPopulation) is float curInterval && curInterval > 0.65f)
            {
                spawnIntervalField.SetValue(npcPopulation, 0.65f);
            }

            if (dayPopulationsField != null)
            {
                Type dayPopType = dayPopulationsField.FieldType.GetElementType();
                if (dayPopType != null)
                {
                    FieldInfo dayField = dayPopType.GetField("day", BindingFlags.Instance | BindingFlags.Public);
                    FieldInfo customersField = dayPopType.GetField("customers", BindingFlags.Instance | BindingFlags.Public);
                    FieldInfo pedestriansField = dayPopType.GetField("pedestrians", BindingFlags.Instance | BindingFlags.Public);
                    if (dayField != null && customersField != null && pedestriansField != null)
                    {
                        (int day, int customers, int pedestrians)[] doubledSpecs =
                        {
                            (1, 4, 2),
                            (2, 6, 4),
                            (3, 8, 6)
                        };
                        Array arr = Array.CreateInstance(dayPopType, doubledSpecs.Length);
                        for (int i = 0; i < doubledSpecs.Length; i++)
                        {
                            object entry = Activator.CreateInstance(dayPopType);
                            dayField.SetValue(entry, doubledSpecs[i].day);
                            customersField.SetValue(entry, doubledSpecs[i].customers);
                            pedestriansField.SetValue(entry, doubledSpecs[i].pedestrians);
                            arr.SetValue(entry, i);
                        }
                        dayPopulationsField.SetValue(npcPopulation, arr);
                    }
                }
            }

            npcPopulation.SetDay(Mathf.Max(1, npcPopulation.Day));
        }

        private void EnsureLightingVariantStabilizer()
        {
            if (GetComponent<StoreLightingVariantStabilizer>() == null)
            {
                gameObject.AddComponent<StoreLightingVariantStabilizer>();
            }
        }

        private static void HideLegacyPrimitiveRegisters()
        {
            GameObject mapRoot = GameObject.Find("ConvenienceStore_Map");
            if (mapRoot == null) return;

            Transform[] descendants = mapRoot.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < descendants.Length; i++)
            {
                Transform tr = descendants[i];
                if (tr == null || !tr.gameObject.activeSelf) continue;
                if (tr.name.StartsWith("Register_Base", StringComparison.Ordinal) ||
                    tr.name.StartsWith("Register_Screen", StringComparison.Ordinal))
                {
                    tr.gameObject.SetActive(false);
                }
            }
        }

        private void Start()
        {
            Type integratedNpcType = Type.GetType("EmployeeVoice.IntegratedNpcSession, Assembly-CSharp");
            if (integratedNpcType != null)
            {
                UnityEngine.Object found = FindAnyObjectByType(integratedNpcType);
                deferredToIntegratedNpcSession = found is MonoBehaviour mb && mb.isActiveAndEnabled;
            }

            if (demoEmployeeAgent == null)
            {
                GameObject empObj = GameObject.Find("Demo_Employee_NPC");
                if (empObj != null)
                {
                    demoEmployeeAgent = empObj.GetComponent<NavMeshAgent>();
                }
            }

            if (demoEmployeeAgent != null && demoEmployeeAgent.isActiveAndEnabled)
            {
                // 좁은 계산대 통로에서 정지한 손님 캡슐에 막혀 [이동 실패(Stalled)]가 나지 않도록
                // 벽/매대 NavMesh 경계는 유지하되 에이전트 간 강제 밀침 충돌 회피를 해제한다.
                demoEmployeeAgent.obstacleAvoidanceType = ObstacleAvoidanceType.NoObstacleAvoidance;
                demoEmployeeAgent.avoidancePriority = 5;
                demoEmployeeAgent.radius = 0.24f;
                demoEmployeeAgent.autoRepath = true;

                if (!demoEmployeeAgent.isOnNavMesh)
                {
                    NavMeshQueryFilter filter = new NavMeshQueryFilter
                    {
                        agentTypeID = demoEmployeeAgent.agentTypeID,
                        areaMask = demoEmployeeAgent.areaMask
                    };

                    if (NavMesh.SamplePosition(demoEmployeeAgent.transform.position, out NavMeshHit hit, 2.5f, filter))
                    {
                        demoEmployeeAgent.Warp(hit.position);
                    }
                }
            }

            SyncNpcState(force: true);
        }

        private void Update()
        {
            SyncNpcState(force: false);
        }

        private void SyncNpcState(bool force)
        {
            if (deferredToIntegratedNpcSession || npcPopulation == null || uiController == null)
            {
                return;
            }

            bool isInGame = uiController.CurrentMode == UiScreenMode.InGame;
            bool shouldPause = !isInGame ||
                               uiController.IsPauseMenuOpen ||
                               uiController.IsSettingsOpen ||
                               uiController.IsTransitionFading;
            if (force || shouldPause != lastPauseState)
            {
                lastPauseState = shouldPause;
                npcPopulation.SetPaused(shouldPause);
            }

            if (!isInGame)
            {
                if (npcPopulation.CustomerTarget != 0 || npcPopulation.PedestrianTarget != 0 || lastDay != -1)
                {
                    npcPopulation.SetCustomerTarget(0);
                    npcPopulation.SetPedestrianTarget(0);
                    lastDay = -1;
                }
                return;
            }

            int day = Mathf.Max(1, uiController.CurrentDayNumber);
            if (force || day != lastDay)
            {
                lastDay = day;
                npcPopulation.SetDay(day);
            }
        }
    }

    /// <summary>
    /// URP 환경에서 낮→밤 전환 시 주광원 셰이더 배리언트가 바뀌거나,
    /// 비(RainFogEffect) 시작/종료 시 RenderSettings.fog(FOG_EXP2) 키워드가 런타임에 토글되면서
    /// 씬 전체가 시안색(Compiling shader)으로 재컴파일되는 현상을 방지하고,
    /// 야간(일몰~새벽)에도 24시간 편의점 실내 천장 LED 조명이 NPC·매대·카운터를 밝게 비추도록 유지한다.
    /// </summary>
    [DefaultExecutionOrder(200)]
    public sealed class StoreLightingVariantStabilizer : MonoBehaviour
    {
        private const float MinMainLightIntensityFloor = 0.01f;
        private const float MinMoonLightIntensityFloor = 0.005f;
        private const float DryInvisibleFogDensity = 0.00001f;

        // 24H 편의점 실내 천장 LED 포인트 라이트(무그림자 3×4 격자: 카운터 z=-2.3 ~ 출입구 z=16.5)
        private static readonly float[] InteriorLightXs = { -4.6f, 0.4f, 5.0f };
        private static readonly float[] InteriorLightZs = { -2.3f, 4.0f, 10.5f, 16.5f };
        private const float InteriorLightHeightY = 2.65f;
        private const float InteriorLightRange = 12.5f;
        private const float DayCeilingLightIntensity = 0.85f;
        private const float NightCeilingLightIntensity = 4.4f;
        private static readonly Color InteriorLedColor = new Color(1.0f, 0.97f, 0.92f, 1f);
        private static readonly Color IndoorNightAmbientBounceFloor = new Color(0.46f, 0.48f, 0.50f, 1f);

        private GameObject interiorLightsRoot;
        private Light[] interiorCeilingLights = Array.Empty<Light>();
        private Light cachedMoonLight;
        private DayNightPresenter cachedDayNightPresenter;
        private StoreUiSessionController cachedUiController;
        private bool capturedSunShadowMode;
        private LightShadows initialSunShadows = LightShadows.Soft;
        private float nextLookupTime;

        public bool SuppressDuringWarmup { get; set; }

        private void Awake()
        {
            RenderSettings.ambientMode = AmbientMode.Flat;
            EnsureFogVariantLocked();
            EnsureInteriorCeilingLights();
            ResolveSceneControllers();
            StabilizeSunAndMoonLights();
            UpdateInteriorStoreLighting();
        }

        private void LateUpdate()
        {
            ResolveSceneControllers();

            // 엔딩 시네마틱 재생 중에는 연출 전용 조명/안개/환경광을 덮어쓰지 않는다.
            if (cachedUiController != null && cachedUiController.IsEndingCinematicPlaying)
            {
                return;
            }

            EnsureFogVariantLocked();
            if (!SuppressDuringWarmup)
            {
                StabilizeSunAndMoonLights();
                UpdateInteriorStoreLighting();
            }
        }

        private static void EnsureFogVariantLocked()
        {
            // RainFogEffect가 비 시작 시 RenderSettings.fog=true (ExponentialSquared)로 켜고
            // 비 종료 시 원래 값으로 복구하므로, 시작부터 시각적으로 0%에 가까운 극소 밀도의
            // ExponentialSquared 안개를 상시 켜 두어 FOG_EXP2 셰이더 배리언트 재컴파일을 원천 차단한다.
            if (!RenderSettings.fog)
            {
                RenderSettings.fog = true;
                RenderSettings.fogMode = FogMode.ExponentialSquared;
                RenderSettings.fogDensity = DryInvisibleFogDensity;
            }
            else if (RenderSettings.fogMode != FogMode.ExponentialSquared && RenderSettings.fogDensity <= 0.0001f)
            {
                RenderSettings.fogMode = FogMode.ExponentialSquared;
                RenderSettings.fogDensity = DryInvisibleFogDensity;
            }
        }

        private void OnDestroy()
        {
            if (interiorLightsRoot != null)
            {
                Destroy(interiorLightsRoot);
                interiorLightsRoot = null;
                interiorCeilingLights = Array.Empty<Light>();
            }
        }

        private void ResolveSceneControllers()
        {
            if (cachedDayNightPresenter != null && cachedUiController != null && cachedMoonLight != null)
            {
                return;
            }

            if (UnityEngine.Time.unscaledTime < nextLookupTime)
            {
                return;
            }

            nextLookupTime = UnityEngine.Time.unscaledTime + 0.5f;

            if (cachedDayNightPresenter == null)
            {
                cachedDayNightPresenter = FindAnyObjectByType<DayNightPresenter>();
            }

            if (cachedUiController == null)
            {
                cachedUiController = FindAnyObjectByType<StoreUiSessionController>();
            }

            if (cachedMoonLight == null)
            {
                CelestialBodyPresenter moonPresenter = FindAnyObjectByType<CelestialBodyPresenter>();
                if (moonPresenter != null)
                {
                    Transform moonTr = moonPresenter.transform.Find("Moon Directional Light (runtime)");
                    if (moonTr != null)
                    {
                        cachedMoonLight = moonTr.GetComponent<Light>();
                    }
                }
            }
        }

        private void StabilizeSunAndMoonLights()
        {
            Light sun = RenderSettings.sun;
            if (sun != null && sun.enabled)
            {
                if (!capturedSunShadowMode)
                {
                    initialSunShadows = sun.shadows != LightShadows.None ? sun.shadows : LightShadows.Soft;
                    capturedSunShadowMode = true;
                }

                if (sun.intensity < MinMainLightIntensityFloor)
                {
                    sun.intensity = MinMainLightIntensityFloor;
                }

                if (sun.shadows != initialSunShadows)
                {
                    sun.shadows = initialSunShadows;
                }

                if (sun.shadowStrength < 0.05f)
                {
                    sun.shadowStrength = 0.05f;
                }
            }

            if (cachedMoonLight != null && cachedMoonLight.enabled && cachedMoonLight.intensity < MinMoonLightIntensityFloor)
            {
                cachedMoonLight.intensity = MinMoonLightIntensityFloor;
            }
        }

        private void EnsureInteriorCeilingLights()
        {
            if (interiorLightsRoot != null && interiorCeilingLights.Length > 0) return;

            interiorLightsRoot = new GameObject("Store_RuntimeInteriorLights");
            interiorLightsRoot.transform.SetParent(transform, false);

            int total = InteriorLightXs.Length * InteriorLightZs.Length;
            interiorCeilingLights = new Light[total];
            int idx = 0;

            for (int zi = 0; zi < InteriorLightZs.Length; zi++)
            {
                for (int xi = 0; xi < InteriorLightXs.Length; xi++)
                {
                    GameObject lightObj = new GameObject($"Store_CeilingLed_{zi}_{xi}");
                    lightObj.transform.SetParent(interiorLightsRoot.transform, false);
                    lightObj.transform.position = new Vector3(InteriorLightXs[xi], InteriorLightHeightY, InteriorLightZs[zi]);

                    Light point = lightObj.AddComponent<Light>();
                    point.type = LightType.Point;
                    point.color = InteriorLedColor;
                    point.intensity = DayCeilingLightIntensity;
                    point.range = InteriorLightRange;
                    point.shadows = LightShadows.None;
                    point.renderMode = LightRenderMode.Auto;
                    interiorCeilingLights[idx++] = point;
                }
            }
        }

        private void UpdateInteriorStoreLighting()
        {
            EnsureInteriorCeilingLights();

            float nightBlend = cachedDayNightPresenter != null
                ? Mathf.Clamp01(cachedDayNightPresenter.NightBlend)
                : (cachedUiController != null && cachedUiController.IsNightTime ? 1f : 0f);

            // 낮에는 은은한 실내 형광등 톤 유지, 일몰~밤에는 24시간 편의점 밝기로 부드럽게 상승
            float targetIntensity = Mathf.Lerp(
                DayCeilingLightIntensity,
                NightCeilingLightIntensity,
                Mathf.SmoothStep(0f, 1f, nightBlend));

            for (int i = 0; i < interiorCeilingLights.Length; i++)
            {
                Light light = interiorCeilingLights[i];
                if (light == null) continue;
                if (!light.enabled) light.enabled = true;
                light.intensity = targetIntensity;
            }

            // 플레이어 카메라가 편의점 실내에 있을 때만 흰 벽·바닥 반사광(실내 간접광) 하한을 보정해
            // 밤에도 NPC 얼굴·매대 물품이 까만 실루엣으로 죽지 않게 유지한다.
            // (외부 로비 카메라에서는 밤 하늘/거리 분위기를 그대로 유지하면서 창문 안쪽만 환하게 빛남)
            if (nightBlend <= 0.01f) return;

            Camera activeCam = Camera.main;
            if (activeCam == null || !activeCam.isActiveAndEnabled) return;

            float interiorFactor = ComputeStoreInteriorFactor(activeCam.transform.position);
            if (interiorFactor <= 0.001f) return;

            float boostWeight = Mathf.SmoothStep(0f, 1f, nightBlend) * interiorFactor;
            Color currentAmbient = RenderSettings.ambientLight;
            RenderSettings.ambientLight = new Color(
                Mathf.Lerp(currentAmbient.r, Mathf.Max(currentAmbient.r, IndoorNightAmbientBounceFloor.r), boostWeight),
                Mathf.Lerp(currentAmbient.g, Mathf.Max(currentAmbient.g, IndoorNightAmbientBounceFloor.g), boostWeight),
                Mathf.Lerp(currentAmbient.b, Mathf.Max(currentAmbient.b, IndoorNightAmbientBounceFloor.b), boostWeight),
                1f);
        }

        private static float ComputeStoreInteriorFactor(Vector3 camPos)
        {
            // 정산 포스기 스튜디오(y=-60) 등 매장 외 공간 제외
            if (camPos.y < -0.5f || camPos.y > 4.2f) return 0f;
            if (camPos.x < -8.2f || camPos.x > 8.8f) return 0f;
            if (camPos.z < -4.2f || camPos.z > 21.5f) return 0f;

            // 출입문(z=18.6~21.5) 경계에서 자연스럽게 페이드
            float zFactor = camPos.z <= 18.6f
                ? 1f
                : Mathf.Clamp01(Mathf.InverseLerp(21.5f, 18.6f, camPos.z));

            float xFactor = 1f;
            if (camPos.x < -7.0f) xFactor = Mathf.Clamp01(Mathf.InverseLerp(-8.2f, -7.0f, camPos.x));
            else if (camPos.x > 7.6f) xFactor = Mathf.Clamp01(Mathf.InverseLerp(8.8f, 7.6f, camPos.x));

            return zFactor * xFactor;
        }
    }
}
