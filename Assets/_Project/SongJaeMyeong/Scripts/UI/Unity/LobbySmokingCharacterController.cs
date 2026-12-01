using System;
using UnityEngine;

namespace OpenSourceTeam6.UI.Unity
{
    using Time = UnityEngine.Time;

    /// <summary>
    /// 로비 화면 편의점 출입문 옆 의자에 앉아 담배 피우는 연출용 캐릭터 컨트롤러.
    /// Sitting_Bench_Idle 루프 위에 왼손 허벅지 거치 + 오른손 무릎↔입가 IK를 얹고,
    /// 의자 높이 및 발바닥 접지를 캐릭터 본에 맞춰 자동 보정한다.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Animator))]
    public sealed class LobbySmokingCharacterController : MonoBehaviour
    {
        [SerializeField, Min(1.5f)] private float cycleSeconds = 5.6f;
        [SerializeField, Range(0f, 35f)] private float spineForwardLeanDegrees = 20f;
        [SerializeField, Range(0f, 30f)] private float chestForwardLeanDegrees = 16f;
        [SerializeField, Range(0f, 40f)] private float headCounterTiltDegrees = 28f;
        [SerializeField] private Transform chairRoot;
        [SerializeField] private Transform chairSeatAssembly;
        [SerializeField] private Transform chairLegsAssembly;

        private Animator animator;
        private Transform hipsBone;
        private Transform spineBone;
        private Transform chestBone;
        private Transform neckBone;
        private Transform headBone;
        private Transform upperLipBone;
        private Transform upperArmBone;
        private Transform forearmBone;
        private Transform rightHandBone;
        private Transform rightIndexPinchBone;
        private Transform rightMiddleBaseBone;
        private Transform rightMiddlePinchBone;
        private Transform leftUpperArmBone;
        private Transform leftForearmBone;
        private Transform leftHandBone;
        private Transform leftUpperLegBone;
        private Transform leftKneeBone;
        private Transform leftFootBone;
        private Transform rightUpperLegBone;
        private Transform rightKneeBone;
        private Transform rightFootBone;

        private Transform cigaretteRoot;
        private Transform emberTipTransform;
        private Renderer emberRenderer;
        private ParticleSystem emberSmoke;
        private Material filterMaterial;
        private Material paperMaterial;
        private Material emberMaterial;
        private Material smokeParticleMaterial;
        private Texture2D smokeTexture;
        private float cycleTimer;
        private float smokeEmitAccumulator;
        private bool emittedExhaleBurst;
        private bool propsBuilt;
        private int chairFitCountdown;

        private void Awake()
        {
            CacheAnimatorAndBones();
        }

        private void OnEnable()
        {
            CacheAnimatorAndBones();
            EnsurePropsBuilt();
            cycleTimer = 0.8f;
            smokeEmitAccumulator = 0f;
            emittedExhaleBurst = false;
            chairFitCountdown = 4;
            if (emberSmoke != null)
            {
                emberSmoke.Clear();
                emberSmoke.Play();
            }
        }

        private void OnDisable()
        {
            if (emberSmoke != null)
            {
                emberSmoke.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }
        }

        private void OnDestroy()
        {
            if (filterMaterial != null) Destroy(filterMaterial);
            if (paperMaterial != null) Destroy(paperMaterial);
            if (emberMaterial != null) Destroy(emberMaterial);
            if (smokeParticleMaterial != null) Destroy(smokeParticleMaterial);
            if (smokeTexture != null) Destroy(smokeTexture);
        }

        private void CacheAnimatorAndBones()
        {
            if (animator == null)
            {
                animator = GetComponent<Animator>();
            }

            if (animator != null)
            {
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                if (animator.isHuman)
                {
                    if (hipsBone == null) hipsBone = animator.GetBoneTransform(HumanBodyBones.Hips);
                    if (spineBone == null) spineBone = animator.GetBoneTransform(HumanBodyBones.Spine);
                    if (chestBone == null) chestBone = animator.GetBoneTransform(HumanBodyBones.Chest);
                    if (neckBone == null) neckBone = animator.GetBoneTransform(HumanBodyBones.Neck);
                    if (headBone == null) headBone = animator.GetBoneTransform(HumanBodyBones.Head);
                    if (upperArmBone == null) upperArmBone = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
                    if (forearmBone == null) forearmBone = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
                    if (rightHandBone == null) rightHandBone = animator.GetBoneTransform(HumanBodyBones.RightHand);
                    if (rightIndexPinchBone == null) rightIndexPinchBone = animator.GetBoneTransform(HumanBodyBones.RightIndexIntermediate);
                    if (rightMiddleBaseBone == null) rightMiddleBaseBone = animator.GetBoneTransform(HumanBodyBones.RightMiddleProximal);
                    if (rightMiddlePinchBone == null) rightMiddlePinchBone = animator.GetBoneTransform(HumanBodyBones.RightMiddleIntermediate);
                    if (leftUpperArmBone == null) leftUpperArmBone = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                    if (leftForearmBone == null) leftForearmBone = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                    if (leftHandBone == null) leftHandBone = animator.GetBoneTransform(HumanBodyBones.LeftHand);
                    if (leftUpperLegBone == null) leftUpperLegBone = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
                    if (leftKneeBone == null) leftKneeBone = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
                    if (leftFootBone == null) leftFootBone = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
                    if (rightUpperLegBone == null) rightUpperLegBone = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
                    if (rightKneeBone == null) rightKneeBone = animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
                    if (rightFootBone == null) rightFootBone = animator.GetBoneTransform(HumanBodyBones.RightFoot);
                }

                if (upperLipBone == null)
                {
                    Transform searchRoot = headBone != null ? headBone : transform;
                    upperLipBone = FindDeepChild(searchRoot, "UpperLip_M") ?? FindDeepChild(searchRoot, "BottomLip_M");
                }
            }

            if (chairRoot == null && transform.parent != null)
            {
                chairRoot = transform.parent.Find("Lobby_OutdoorChair");
            }
            if (chairRoot != null)
            {
                if (chairSeatAssembly == null) chairSeatAssembly = chairRoot.Find("ChairSeatAssembly");
                if (chairLegsAssembly == null) chairLegsAssembly = chairRoot.Find("ChairLegsAssembly");
            }
        }

        private static Transform FindDeepChild(Transform root, string targetName)
        {
            if (root == null) return null;
            if (root.name == targetName) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform found = FindDeepChild(root.GetChild(i), targetName);
                if (found != null) return found;
            }
            return null;
        }

        private void EnsurePropsBuilt()
        {
            if (propsBuilt) return;
            propsBuilt = true;

            GameObject propObj = new GameObject("LobbyCigaretteProp");
            cigaretteRoot = propObj.transform;
            cigaretteRoot.SetParent(transform, false);
            cigaretteRoot.localPosition = Vector3.zero;
            cigaretteRoot.localRotation = Quaternion.identity;
            cigaretteRoot.localScale = Vector3.one;

            Shader litShader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            filterMaterial = CreateSolidMaterial(litShader, new Color(0.76f, 0.45f, 0.18f, 1f), Color.black);
            paperMaterial = CreateSolidMaterial(litShader, new Color(0.98f, 0.98f, 0.96f, 1f), new Color(0.14f, 0.14f, 0.14f, 1f));
            emberMaterial = CreateSolidMaterial(litShader, new Color(1.0f, 0.30f, 0.05f, 1f), new Color(1.6f, 0.38f, 0.04f, 1f));

            // 로비 카메라 원거리에서도 선명하게 보이는 로우폴리 네모 담배 (갈색 필터 큐브 + 흰색 몸통 큐브 + 주황 불씨 큐브)
            CreateSegment("Cigarette_Filter", cigaretteRoot, new Vector3(0f, 0.019f, 0f), new Vector3(0.021f, 0.038f, 0.021f), filterMaterial);
            CreateSegment("Cigarette_Paper", cigaretteRoot, new Vector3(0f, 0.077f, 0f), new Vector3(0.020f, 0.078f, 0.020f), paperMaterial);
            GameObject emberObj = CreateSegment("Cigarette_Ember", cigaretteRoot, new Vector3(0f, 0.124f, 0f), new Vector3(0.0205f, 0.016f, 0.0205f), emberMaterial);
            emberRenderer = emberObj.GetComponent<Renderer>();

            GameObject tipObj = new GameObject("CigaretteEmberTip");
            emberTipTransform = tipObj.transform;
            emberTipTransform.SetParent(cigaretteRoot, false);
            emberTipTransform.localPosition = new Vector3(0f, 0.134f, 0f);

            CreateSmokeParticleSystem();
        }

        private static GameObject CreateSegment(string partName, Transform parent, Vector3 localPos, Vector3 localScale, Material mat)
        {
            GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = partName;
            Collider col = cube.GetComponent<Collider>();
            if (col != null) Destroy(col);
            cube.transform.SetParent(parent, false);
            cube.transform.localPosition = localPos;
            cube.transform.localRotation = Quaternion.identity;
            cube.transform.localScale = localScale;
            Renderer rend = cube.GetComponent<Renderer>();
            if (rend != null && mat != null)
            {
                rend.sharedMaterial = mat;
                rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            return cube;
        }

        private static Material CreateSolidMaterial(Shader shader, Color baseColor, Color emissionColor)
        {
            if (shader == null) return null;
            Material mat = new Material(shader);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", baseColor);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", baseColor);
            if (emissionColor.maxColorComponent > 0.01f && mat.HasProperty("_EmissionColor"))
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", emissionColor);
            }
            return mat;
        }

        private void CreateSmokeParticleSystem()
        {
            GameObject smokeObj = new GameObject("CigaretteSmokeParticles");
            smokeObj.transform.SetParent(transform, false);
            smokeObj.transform.localPosition = Vector3.zero;
            smokeObj.transform.localRotation = Quaternion.identity;
            smokeObj.transform.localScale = Vector3.one;

            ParticleSystem ps = smokeObj.AddComponent<ParticleSystem>();
            ParticleSystem.MainModule main = ps.main;
            main.loop = true;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.8f, 2.8f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0f, 0f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.055f, 0.11f);
            main.startColor = new Color(0.90f, 0.93f, 0.97f, 0.42f);
            main.gravityModifier = -0.05f;
            main.maxParticles = 64;

            // LateUpdate의 2-Bone IK 완료 직후 실제 담배 끝·입 위치에서만 Emit하도록 자동 방출을 끈다
            ParticleSystem.EmissionModule emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;

            ParticleSystem.ShapeModule shape = ps.shape;
            shape.enabled = false;

            ParticleSystem.VelocityOverLifetimeModule vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(-0.04f, 0.05f);
            vel.y = new ParticleSystem.MinMaxCurve(0.14f, 0.24f);
            vel.z = new ParticleSystem.MinMaxCurve(-0.03f, 0.03f);

            ParticleSystem.SizeOverLifetimeModule size = ps.sizeOverLifetime;
            size.enabled = true;
            AnimationCurve sizeCurve = new AnimationCurve(
                new Keyframe(0f, 0.45f),
                new Keyframe(0.35f, 1.0f),
                new Keyframe(1f, 2.3f));
            size.size = new ParticleSystem.MinMaxCurve(1f, sizeCurve);

            ParticleSystem.ColorOverLifetimeModule colOverLife = ps.colorOverLifetime;
            colOverLife.enabled = true;
            Gradient grad = new Gradient();
            grad.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(0.90f, 0.93f, 0.98f), 0f),
                    new GradientColorKey(new Color(0.76f, 0.80f, 0.86f), 1f)
                },
                new[]
                {
                    new GradientAlphaKey(0f, 0f),
                    new GradientAlphaKey(0.45f, 0.16f),
                    new GradientAlphaKey(0f, 1f)
                });
            colOverLife.color = new ParticleSystem.MinMaxGradient(grad);

            smokeTexture = BuildSoftCircleTexture(64);
            Shader particleShader = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Sprites/Default");
            ParticleSystemRenderer psRenderer = smokeObj.GetComponent<ParticleSystemRenderer>();
            if (psRenderer != null && particleShader != null)
            {
                smokeParticleMaterial = new Material(particleShader);
                if (smokeParticleMaterial.HasProperty("_Surface")) smokeParticleMaterial.SetFloat("_Surface", 1f);
                if (smokeParticleMaterial.HasProperty("_Blend")) smokeParticleMaterial.SetFloat("_Blend", 0f);
                if (smokeParticleMaterial.HasProperty("_AlphaClip")) smokeParticleMaterial.SetFloat("_AlphaClip", 0f);
                if (smokeParticleMaterial.HasProperty("_SrcBlend")) smokeParticleMaterial.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                if (smokeParticleMaterial.HasProperty("_DstBlend")) smokeParticleMaterial.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                if (smokeParticleMaterial.HasProperty("_SrcBlendAlpha")) smokeParticleMaterial.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
                if (smokeParticleMaterial.HasProperty("_DstBlendAlpha")) smokeParticleMaterial.SetFloat("_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                if (smokeParticleMaterial.HasProperty("_ZWrite")) smokeParticleMaterial.SetFloat("_ZWrite", 0f);
                if (smokeParticleMaterial.HasProperty("_Cull")) smokeParticleMaterial.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
                smokeParticleMaterial.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                smokeParticleMaterial.DisableKeyword("_ALPHATEST_ON");
                smokeParticleMaterial.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                smokeParticleMaterial.DisableKeyword("_ALPHAMODULATE_ON");
                smokeParticleMaterial.SetOverrideTag("RenderType", "Transparent");
                smokeParticleMaterial.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
                if (smokeParticleMaterial.HasProperty("_BaseMap")) smokeParticleMaterial.SetTexture("_BaseMap", smokeTexture);
                if (smokeParticleMaterial.HasProperty("_MainTex")) smokeParticleMaterial.SetTexture("_MainTex", smokeTexture);
                if (smokeParticleMaterial.HasProperty("_BaseColor")) smokeParticleMaterial.SetColor("_BaseColor", new Color(1f, 1f, 1f, 0.72f));
                if (smokeParticleMaterial.HasProperty("_Color")) smokeParticleMaterial.SetColor("_Color", new Color(1f, 1f, 1f, 0.72f));
                psRenderer.sharedMaterial = smokeParticleMaterial;
                psRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                psRenderer.receiveShadows = false;
            }

            emberSmoke = ps;
        }

        private static Texture2D BuildSoftCircleTexture(int size)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            float half = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - half) / half;
                    float dy = (y - half) / half;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    float alpha = Mathf.Clamp01(1f - dist);
                    alpha = alpha * alpha * (3f - 2f * alpha);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
                }
            }
            tex.Apply(false, true);
            return tex;
        }

        private void Update()
        {
            float duration = Mathf.Max(1.5f, cycleSeconds);
            cycleTimer = Mathf.Repeat(cycleTimer + Time.deltaTime, duration);
            float phase = cycleTimer / duration;

            if (phase < 0.40f)
            {
                emittedExhaleBurst = false;
            }

            if (emberMaterial != null && emberMaterial.HasProperty("_EmissionColor"))
            {
                float puffGlow = (phase >= 0.58f && phase <= 0.76f) ? 2.6f : 1.15f;
                emberMaterial.SetColor("_EmissionColor", new Color(1.0f, 0.30f, 0.04f, 1f) * puffGlow);
                if (emberRenderer != null)
                {
                    emberRenderer.sharedMaterial = emberMaterial;
                }
            }
        }

        private void LateUpdate()
        {
            if (chairFitCountdown > 0)
            {
                chairFitCountdown--;
                AlignSeatedFeetAndChair();
            }

            ApplySlouchAndSmokingPose();
        }

        private void ApplySlouchAndSmokingPose()
        {
            Transform heroSpace = transform.parent != null ? transform.parent : transform;
            Vector3 bodyForward = Vector3.ProjectOnPlane(heroSpace.forward, Vector3.up);
            if (bodyForward.sqrMagnitude < 0.0001f) bodyForward = Vector3.forward;
            bodyForward.Normalize();
            Vector3 bodyUp = Vector3.up;
            Vector3 bodyRight = Vector3.Cross(bodyUp, bodyForward).normalized;

            float duration = Mathf.Max(1.5f, cycleSeconds);
            float phase = Mathf.Clamp01(cycleTimer / duration);

            // 1. 허리·가슴 앞으로 숙이고 고개만 살짝 들어 정면을 응시 (4번 레퍼런스)
            float breathLean = Mathf.Sin(phase * Mathf.PI * 2f) * 1.2f;
            if (spineBone != null && spineForwardLeanDegrees > 0.01f)
            {
                spineBone.rotation = Quaternion.AngleAxis(spineForwardLeanDegrees + breathLean, bodyRight) * spineBone.rotation;
            }
            if (chestBone != null && chestForwardLeanDegrees > 0.01f)
            {
                chestBone.rotation = Quaternion.AngleAxis(chestForwardLeanDegrees, bodyRight) * chestBone.rotation;
            }
            if (neckBone != null && headCounterTiltDegrees > 0.01f)
            {
                neckBone.rotation = Quaternion.AngleAxis(-headCounterTiltDegrees * 0.45f, bodyRight) * neckBone.rotation;
            }
            if (headBone != null)
            {
                headBone.rotation =
                    Quaternion.AngleAxis(8f, bodyUp) *
                    Quaternion.AngleAxis(-headCounterTiltDegrees * 0.55f, bodyRight) *
                    headBone.rotation;
            }

            // 2. 왼팔: 왼쪽 허벅지·무릎 위에 편하게 거치
            if (leftUpperArmBone != null && leftForearmBone != null && leftHandBone != null)
            {
                Vector3 leftThighTarget = (leftUpperLegBone != null && leftKneeBone != null)
                    ? Vector3.Lerp(leftUpperLegBone.position, leftKneeBone.position, 0.72f) + bodyUp * 0.065f + bodyForward * 0.02f
                    : leftUpperArmBone.position - bodyRight * 0.06f + bodyForward * 0.25f - bodyUp * 0.34f;
                Vector3 leftElbowPole = leftKneeBone != null
                    ? leftKneeBone.position - bodyRight * 0.18f + bodyUp * 0.14f - bodyForward * 0.18f
                    : leftUpperArmBone.position - bodyRight * 0.24f - bodyUp * 0.28f + bodyForward * 0.10f;

                SolveTwoBoneLimb(leftUpperArmBone, leftForearmBone, leftHandBone, leftThighTarget, leftElbowPole);
            }

            // 3. 오른팔: 오른쪽 무릎 위 거치 ↔ 입 중앙 앞 흡연 자세 (귀 옆 통화 각도 제거)
            if (upperArmBone == null || forearmBone == null || rightHandBone == null) return;

            float raiseT;
            if (phase < 0.44f)
            {
                raiseT = 0f;
            }
            else if (phase < 0.62f)
            {
                raiseT = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.44f, 0.62f, phase));
            }
            else if (phase < 0.78f)
            {
                raiseT = 1f;
            }
            else if (phase < 0.96f)
            {
                raiseT = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.78f, 0.96f, phase));
            }
            else
            {
                raiseT = 0f;
            }

            Vector3 kneeRestTarget = rightKneeBone != null
                ? rightKneeBone.position + bodyUp * 0.07f + bodyForward * 0.06f + bodyRight * 0.01f
                : upperArmBone.position + bodyForward * 0.25f + bodyRight * 0.04f - bodyUp * 0.34f;

            Vector3 mouthPos = upperLipBone != null
                ? upperLipBone.position + bodyForward * 0.025f
                : (neckBone != null && headBone != null)
                    ? Vector3.Lerp(neckBone.position, headBone.position, 0.30f) + bodyForward * 0.11f
                    : (headBone != null
                        ? headBone.position - bodyUp * 0.085f + bodyForward * 0.11f
                        : upperArmBone.position + bodyForward * 0.18f + bodyUp * 0.14f);

            float pinchDist = (rightHandBone != null && rightMiddlePinchBone != null)
                ? Mathf.Clamp(Vector3.Distance(rightHandBone.position, rightMiddlePinchBone.position), 0.11f, 0.17f)
                : 0.145f;
            Vector3 wristOffsetDir = (-bodyUp * 0.65f + bodyForward * 0.68f + bodyRight * 0.34f).normalized;
            Vector3 puffWristTarget = mouthPos + wristOffsetDir * pinchDist;

            Vector3 desiredRightWrist = Vector3.Lerp(kneeRestTarget, puffWristTarget, raiseT);

            Vector3 restElbowPole = rightKneeBone != null
                ? rightKneeBone.position + bodyRight * 0.16f + bodyUp * 0.14f - bodyForward * 0.18f
                : upperArmBone.position + bodyRight * 0.20f - bodyUp * 0.28f + bodyForward * 0.14f;
            Vector3 puffElbowPole = rightKneeBone != null
                ? rightKneeBone.position + bodyRight * 0.16f + bodyUp * 0.08f - bodyForward * 0.06f
                : upperArmBone.position + bodyRight * 0.18f - bodyUp * 0.24f + bodyForward * 0.26f;
            Vector3 rightElbowPole = Vector3.Lerp(restElbowPole, puffElbowPole, raiseT);

            SolveTwoBoneLimb(upperArmBone, forearmBone, rightHandBone, desiredRightWrist, rightElbowPole);

            // 4. 오른손 손목 방향: 무릎 거치 시 아래·앞쪽, 입에 가져갈 때 입술 바로 앞쪽으로 자연스럽게 정렬
            if (rightMiddleBaseBone != null)
            {
                Vector3 currentFingersDir = rightMiddleBaseBone.position - rightHandBone.position;
                if (currentFingersDir.sqrMagnitude > 0.00001f)
                {
                    Vector3 restHandAim = (bodyForward * 0.7f - bodyUp * 0.7f + bodyRight * 0.15f).normalized;
                    Vector3 puffHandAim = ((mouthPos + bodyForward * 0.02f - bodyUp * 0.01f) - rightHandBone.position).normalized;
                    if (puffHandAim.sqrMagnitude < 0.001f) puffHandAim = bodyUp;
                    Vector3 desiredHandAim = Vector3.Slerp(restHandAim, puffHandAim, raiseT).normalized;
                    Quaternion handSteer = Quaternion.FromToRotation(currentFingersDir.normalized, desiredHandAim);
                    rightHandBone.rotation = Quaternion.Slerp(
                        rightHandBone.rotation,
                        handSteer * rightHandBone.rotation,
                        Mathf.Lerp(0.45f, 0.90f, raiseT));
                }
            }

            // 5. 네모난 담배(갈색 필터 + 흰색 몸통 + 불씨)를 검지·중지 사이에 끼우고 바깥쪽으로 뻗도록 정렬
            if (cigaretteRoot != null)
            {
                Vector3 pinchPos;
                if (rightIndexPinchBone != null && rightMiddlePinchBone != null)
                {
                    pinchPos = Vector3.Lerp(rightIndexPinchBone.position, rightMiddlePinchBone.position, 0.5f);
                }
                else if (rightMiddlePinchBone != null)
                {
                    pinchPos = rightMiddlePinchBone.position;
                }
                else
                {
                    Vector3 fallbackFingers = rightMiddleBaseBone != null
                        ? (rightMiddleBaseBone.position - rightHandBone.position).normalized
                        : bodyForward;
                    pinchPos = rightHandBone.position + fallbackFingers * 0.115f;
                }

                Vector3 restCigDir = (bodyForward * 0.78f + bodyRight * 0.50f + bodyUp * 0.18f).normalized;
                Vector3 puffCigDir = (bodyForward * 0.88f + bodyRight * 0.42f - bodyUp * 0.10f).normalized;
                Vector3 cigDir = Vector3.Slerp(restCigDir, puffCigDir, raiseT).normalized;

                cigaretteRoot.position = pinchPos - cigDir * 0.022f;
                cigaretteRoot.rotation = Quaternion.FromToRotation(Vector3.up, cigDir);
            }

            // 6. LateUpdate IK 및 담배 배치 완료 직후 실제 불씨 큐브 끝·입 위치에서 연기 방출
            EmitPostIkSmoke(phase, mouthPos, bodyForward);
        }

        private void EmitPostIkSmoke(float phase, Vector3 mouthPos, Vector3 bodyForward)
        {
            if (emberSmoke == null || emberTipTransform == null) return;

            Vector3 tipWorld = emberTipTransform.position;
            emberSmoke.transform.position = tipWorld;

            smokeEmitAccumulator += Time.deltaTime * 8f;
            int emitCount = Mathf.Min(4, Mathf.FloorToInt(smokeEmitAccumulator));
            if (emitCount > 0)
            {
                smokeEmitAccumulator -= emitCount;
                for (int i = 0; i < emitCount; i++)
                {
                    ParticleSystem.EmitParams ep = new ParticleSystem.EmitParams
                    {
                        position = tipWorld + UnityEngine.Random.insideUnitSphere * 0.008f,
                        velocity = Vector3.up * UnityEngine.Random.Range(0.10f, 0.18f) +
                                   bodyForward * UnityEngine.Random.Range(0.01f, 0.04f)
                    };
                    emberSmoke.Emit(ep, 1);
                }
            }

            if (phase >= 0.78f && !emittedExhaleBurst)
            {
                emittedExhaleBurst = true;
                Vector3 exhaleOrigin = mouthPos + bodyForward * 0.04f;
                for (int i = 0; i < 5; i++)
                {
                    ParticleSystem.EmitParams exhaleEp = new ParticleSystem.EmitParams
                    {
                        position = exhaleOrigin + UnityEngine.Random.insideUnitSphere * 0.015f,
                        velocity = bodyForward * UnityEngine.Random.Range(0.12f, 0.22f) +
                                   Vector3.up * UnityEngine.Random.Range(0.10f, 0.18f) +
                                   UnityEngine.Random.insideUnitSphere * 0.03f,
                        startSize = UnityEngine.Random.Range(0.07f, 0.12f)
                    };
                    emberSmoke.Emit(exhaleEp, 1);
                }
            }
        }

        private static void SolveTwoBoneLimb(
            Transform upper,
            Transform lower,
            Transform end,
            Vector3 targetPos,
            Vector3 polePos)
        {
            if (upper == null || lower == null || end == null) return;

            Vector3 a = upper.position;
            Vector3 b = lower.position;
            Vector3 c = end.position;

            float len1 = Vector3.Distance(a, b);
            float len2 = Vector3.Distance(b, c);
            if (len1 < 0.001f || len2 < 0.001f) return;

            Vector3 toTarget = targetPos - a;
            float sqrDist = toTarget.sqrMagnitude;
            if (sqrDist < 0.00001f) return;

            float rawDist = Mathf.Sqrt(sqrDist);
            float minDist = Mathf.Abs(len1 - len2) + 0.015f;
            float maxDist = (len1 + len2) * 0.985f;
            float d = Mathf.Clamp(rawDist, minDist, maxDist);
            Vector3 dir = toTarget / rawDist;

            Vector3 toPole = polePos - a;
            Vector3 poleProj = toPole - dir * Vector3.Dot(toPole, dir);
            if (poleProj.sqrMagnitude < 0.00001f)
            {
                poleProj = Vector3.down - dir * Vector3.Dot(Vector3.down, dir);
            }
            if (poleProj.sqrMagnitude < 0.00001f)
            {
                poleProj = Vector3.forward - dir * Vector3.Dot(Vector3.forward, dir);
            }
            Vector3 poleDir = poleProj.normalized;

            float cosAngle = Mathf.Clamp((len1 * len1 + d * d - len2 * len2) / (2f * len1 * d), -1f, 1f);
            float sinAngle = Mathf.Sqrt(Mathf.Max(0f, 1f - cosAngle * cosAngle));
            Vector3 desiredElbow = a + (dir * cosAngle + poleDir * sinAngle) * len1;

            Vector3 curUpperDir = (lower.position - upper.position).normalized;
            Vector3 wantUpperDir = (desiredElbow - upper.position).normalized;
            upper.rotation = Quaternion.FromToRotation(curUpperDir, wantUpperDir) * upper.rotation;

            Vector3 curLowerDir = (end.position - lower.position).normalized;
            Vector3 desiredEnd = a + dir * d;
            Vector3 wantLowerDir = (desiredEnd - lower.position).normalized;
            if (curLowerDir.sqrMagnitude > 0.0001f && wantLowerDir.sqrMagnitude > 0.0001f)
            {
                lower.rotation = Quaternion.FromToRotation(curLowerDir, wantLowerDir) * lower.rotation;
            }
        }

        private void AlignSeatedFeetAndChair()
        {
            Transform heroRoot = transform.parent;
            if (heroRoot == null) return;

            float verticalAdjust = 0f;
            if (leftFootBone != null && rightFootBone != null)
            {
                float leftLocalY = heroRoot.InverseTransformPoint(leftFootBone.position).y;
                float rightLocalY = heroRoot.InverseTransformPoint(rightFootBone.position).y;
                float lowestSoleY = Mathf.Min(leftLocalY, rightLocalY) - 0.075f;
                if (Mathf.Abs(lowestSoleY) > 0.015f && Mathf.Abs(lowestSoleY) < 0.35f)
                {
                    Vector3 lp = transform.localPosition;
                    float targetY = Mathf.Clamp(lp.y - lowestSoleY, -0.25f, 0.25f);
                    verticalAdjust = targetY - lp.y;
                    lp.y = targetY;
                    transform.localPosition = lp;
                }
            }

            if (chairRoot == null || chairRoot.parent == null || hipsBone == null) return;

            Transform chairSpace = chairRoot.parent;
            Vector3 hipsLocal = chairSpace.InverseTransformPoint(hipsBone.position);
            hipsLocal.y += verticalAdjust;

            Vector3 thighAnchorLocal = hipsLocal;
            if (leftUpperLegBone != null && rightUpperLegBone != null)
            {
                Vector3 thighsWorld = Vector3.Lerp(leftUpperLegBone.position, rightUpperLegBone.position, 0.5f);
                thighAnchorLocal = chairSpace.InverseTransformPoint(thighsWorld);
                thighAnchorLocal.y += verticalAdjust;
            }

            float seatHeight = Mathf.Clamp(Mathf.Min(hipsLocal.y - 0.09f, thighAnchorLocal.y - 0.075f), 0.30f, 0.56f);
            chairRoot.localPosition = new Vector3(thighAnchorLocal.x, 0f, thighAnchorLocal.z + 0.05f);

            if (chairSeatAssembly != null)
            {
                chairSeatAssembly.localPosition = new Vector3(0f, seatHeight, 0f);
            }

            if (chairLegsAssembly != null)
            {
                chairLegsAssembly.localScale = new Vector3(1f, seatHeight / 0.44f, 1f);
            }
        }
    }
}
