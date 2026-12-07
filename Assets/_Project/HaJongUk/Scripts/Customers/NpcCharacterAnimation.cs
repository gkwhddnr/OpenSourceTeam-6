using UnityEngine;

namespace OpenSourceTeam6.Customers.Unity
{
    public enum NpcAnimationState
    {
        Idle,
        Walk,
        Run,
        Pickup,
        Wait,
        Ask,
        Stock,
        Clean,
        Rest,
        Point,
        Anger,
        Checkout,
        SitDown,
        Seated,
        DiscardTrash,
        CarryTrash,
        Consider,
        RequestCheckout,
        Handoff,
        ShelfSweep,
        GroundPickup,
        EatBowl,
        EatPlate,
        Drink,
        CleanTable,
        CrouchInteract,
        Sneak,
        NinjaSprint,
        Suspicious,
        StopGesture,
        Surrender,
        PhoneCall,
        WalkTexting,
        IdleTexting,
        ThumbsUp,
        Celebrate,
        Confetti,
        FallReaction,
        Lonely,
        Warn,
        StockSlip,
        WalkFall,
        WalkFallRecover,
        DiningStandUp,
        EscortedWalk,
        FireRecoil,
        CuffedIdle
    }

    public enum AngerGesture { Shout, Finger, Frown, CounterStrike }

    [DisallowMultipleComponent]
    [RequireComponent(typeof(Animator))]
    public sealed class NpcCharacterAnimation : MonoBehaviour
    {
        private readonly struct HandTarget
        {
            public readonly Vector3 Position;
            public readonly float Weight;
            public readonly bool GuideElbow;

            public HandTarget(Vector3 position, float weight, bool guideElbow = false)
            {
                Position = position;
                Weight = weight;
                GuideElbow = guideElbow;
            }
        }

        internal const float SitDownSeconds = 1.15f;
        private const int BaseLayer = 0;
        private const float TransitionSeconds = 0.12f;
        private Animator animator;
        private Transform upperArm;
        private Transform forearm;
        private Transform rightHand;
        private Transform leftUpperArm;
        private Transform leftForearm;
        private Transform leftHand;
        private Transform rightIndexBase;
        private Transform rightMiddleBase;
        private Transform rightLittleBase;
        private NpcAnimationState? shownState;
        private NpcAnimationState walkFallPhase;
        private NpcFallPose fallPose;
        private Vector3? interactionTarget;
        private float interactionProgress;
        private bool paused;
        private float speedBeforePause;
        private bool hasSmoothedTarget;
        private Vector3 smoothedTarget;
        private float smoothedWeight;
        private float smoothedElbowWeight;
        private AngerGesture angerGesture;
        private Vector3 strikeTarget;
        private float angerProgress;
        private NpcFacialExpression facialExpression;
        private float lookAtSeed;
        private float smoothedLookWeight;
        private Vector3 smoothedLookTarget;
        private bool hasSmoothedLookTarget;

        public void SetAngerGesture(AngerGesture gesture, float progress, Vector3 target)
        {
            angerGesture = gesture;
            angerProgress = progress;
            strikeTarget = target;
        }

        public bool IsAngerGestureActive =>
            (shownState == NpcAnimationState.Anger && angerGesture == AngerGesture.Shout) ||
            angerGesture == AngerGesture.Frown ||
            angerGesture == AngerGesture.Finger ||
            angerGesture == AngerGesture.CounterStrike;

        private void Update() => fallPose?.RestoreVisualHeight();

        private void LateUpdate()
        {
            if (shownState == NpcAnimationState.WalkFall)
                fallPose?.Apply(interactionProgress);

            bool shouting = shownState == NpcAnimationState.Anger && angerGesture == AngerGesture.Shout;
            if (!shouting && angerGesture != AngerGesture.Frown)
            {
                facialExpression?.Clear();
                return;
            }

            facialExpression ??= new NpcFacialExpression(animator);
            float progress = shouting && angerProgress == 0f ? interactionProgress : angerProgress;
            facialExpression.Show(shouting, ReachEnvelope(progress));
        }

        private void OnDisable()
        {
            fallPose?.RestoreVisualHeight();
            facialExpression?.Clear();
            smoothedLookWeight = 0f;
            hasSmoothedLookTarget = false;
        }

        private void OnDestroy() => fallPose?.Release();

        public Transform RightHand
        {
            get
            {
                CacheRig();
                return rightHand;
            }
        }

        public bool TryGetRightHandGrip(float propHalfHeight, out Pose grip)
        {
            CacheRig();
            grip = default;
            if (rightHand == null) return false;

            if (!TryGetPalmAxes(out Vector3 fingers, out Vector3 back))
            {
                grip = new Pose(rightHand.position + transform.forward * 0.045f -
                    transform.up * (propHalfHeight + 0.008f), transform.rotation);
                return true;
            }

            Vector3 palmCenter = Vector3.Lerp(rightHand.position, rightMiddleBase.position, 0.72f);
            grip = new Pose(palmCenter - back * (propHalfHeight + 0.008f), Quaternion.LookRotation(fingers, back));
            return true;
        }

        public bool TryGetRightHandPalmFrame(out Vector3 palmCenter, out Vector3 fingers, out Vector3 back)
        {
            CacheRig();
            palmCenter = Vector3.zero;
            fingers = -transform.up;
            back = transform.right;
            if (rightHand == null) return false;

            if (!TryGetPalmAxes(out fingers, out back))
            {
                palmCenter = rightHand.position + transform.forward * 0.045f;
                fingers = -transform.up;
                back = transform.right;
                return true;
            }

            palmCenter = Vector3.Lerp(rightHand.position, rightMiddleBase.position, 0.78f);
            return true;
        }

        public NpcAnimationState CurrentState => shownState ?? NpcAnimationState.Idle;

        private void Awake()
        {
            lookAtSeed = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
            CacheRig();
        }

        public bool CanShow(NpcAnimationState state)
        {
            CacheRig();
            return animator.isActiveAndEnabled && animator.layerCount > BaseLayer &&
                animator.HasState(BaseLayer, StateHash(state)) &&
                (state != NpcAnimationState.WalkFall ||
                    (animator.HasState(BaseLayer, StateHash(NpcAnimationState.Walk)) &&
                     animator.HasState(BaseLayer, StateHash(NpcAnimationState.CrouchInteract)) &&
                     animator.HasState(BaseLayer, StateHash(NpcAnimationState.WalkFallRecover))));
        }

        private int StateHash(NpcAnimationState state)
        {
            var clip = state switch
            {
                NpcAnimationState.Checkout or NpcAnimationState.DiscardTrash or NpcAnimationState.FireRecoil
                    or NpcAnimationState.CuffedIdle => NpcAnimationState.Idle,
                NpcAnimationState.CarryTrash or NpcAnimationState.EscortedWalk => NpcAnimationState.Walk,
                NpcAnimationState.Consider => NpcAnimationState.Wait,
                NpcAnimationState.RequestCheckout => NpcAnimationState.Ask,
                _ => state
            };
            return Animator.StringToHash(animator.GetLayerName(BaseLayer) + "." + clip);
        }

        public void Show(NpcAnimationState state, Vector3? target = null, float progress = 0f)
        {
            CacheRig();
            interactionTarget = target;
            float previousProgress = interactionProgress;
            interactionProgress = Mathf.Clamp01(progress);
            if (!animator.isActiveAndEnabled || animator.layerCount <= BaseLayer)
                return;

            NpcAnimationState clipState = state;
            if (state == NpcAnimationState.WalkFall)
            {
                bool restarting = shownState != state || interactionProgress < previousProgress;
                if (restarting)
                {
                    fallPose ??= new NpcFallPose(animator);
                    fallPose.Begin();
                }
                if (interactionProgress >= NpcMistakeMotion.WalkFallRiseProgress) clipState = NpcAnimationState.WalkFallRecover;
                else if (interactionProgress >= NpcMistakeMotion.WalkFallCrouchProgress) clipState = NpcAnimationState.CrouchInteract;
                else if (interactionProgress < NpcMistakeMotion.WalkFallStartProgress) clipState = NpcAnimationState.Walk;
                if (!restarting && walkFallPhase == clipState) return;
                if (restarting && shownState == NpcAnimationState.Walk && clipState == NpcAnimationState.Walk)
                {
                    shownState = state;
                    walkFallPhase = clipState;
                    return;
                }
            }
            else if (shownState == state)
                return;

            int stateHash = StateHash(clipState);
            if (!animator.HasState(BaseLayer, stateHash))
                return;

            shownState = state;
            walkFallPhase = clipState;
            float transition = state == NpcAnimationState.WalkFall ? clipState switch
            {
                NpcAnimationState.WalkFall => 0.08f,
                NpcAnimationState.CrouchInteract => NpcMistakeMotion.WalkFallKneelBlendSeconds,
                NpcAnimationState.WalkFallRecover => NpcMistakeMotion.WalkFallRiseBlendSeconds,
                _ => TransitionSeconds
            } : TransitionSeconds;
            animator.CrossFadeInFixedTime(stateHash, transition, BaseLayer);
        }

        internal void Replay(NpcAnimationState state, Vector3? target = null)
        {
            shownState = null;
            Show(state, target);
        }

        public void SetPaused(bool value)
        {
            CacheRig();
            if (paused == value)
                return;

            if (value)
                speedBeforePause = animator.speed;
            animator.speed = value ? 0f : speedBeforePause;
            paused = value;
        }

        private void CacheRig()
        {
            if (animator == null)
            {
                animator = GetComponent<Animator>();
                // The navigation root, rather than the animation clip, owns NPC movement.
                animator.applyRootMotion = false;
            }

            if (rightHand != null || animator.avatar == null || !animator.avatar.isValid || !animator.isHuman)
                return;

            upperArm = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            forearm = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
            rightHand = animator.GetBoneTransform(HumanBodyBones.RightHand);
            leftUpperArm = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            leftForearm = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            leftHand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
            rightIndexBase = animator.GetBoneTransform(HumanBodyBones.RightIndexProximal);
            rightMiddleBase = animator.GetBoneTransform(HumanBodyBones.RightMiddleProximal);
            rightLittleBase = animator.GetBoneTransform(HumanBodyBones.RightLittleProximal);
        }

        private void OnAnimatorIK(int layerIndex)
        {
            if (layerIndex != BaseLayer || upperArm == null || forearm == null || rightHand == null)
                return;

            if (shownState == NpcAnimationState.WalkFall)
            {
                fallPose?.ApplyRecoveryIK(interactionProgress);
                return;
            }

            float reach = (Vector3.Distance(upperArm.position, forearm.position) +
                           Vector3.Distance(forearm.position, rightHand.position)) * 0.94f;
            ApplyEventLookAndLeftHand();
            if (shownState == NpcAnimationState.FireRecoil)
            {
                float recoil = FireRecoilWeight(interactionProgress);
                BendTorso(HumanBodyBones.Spine, transform.right, -12f * recoil);
                BendTorso(HumanBodyBones.Chest, transform.right, -7f * recoil);
            }
            animator.SetIKRotationWeight(AvatarIKGoal.RightHand, 0f);
            animator.SetIKHintPositionWeight(AvatarIKHint.RightElbow, 0f);
            if (angerGesture is AngerGesture.Finger or AngerGesture.CounterStrike)
                ApplyAngerRightHand(reach);
            else
                ApplyInteractionRightHand(reach);
        }

        private void ApplyAngerRightHand(float reach)
        {
            bool finger = angerGesture == AngerGesture.Finger;
            Vector3 up = transform.up;
            Vector3 toward = Vector3.ProjectOnPlane(strikeTarget - transform.position, up).normalized;
            if (toward == Vector3.zero) toward = transform.forward;
            Vector3 outward = transform.right;
            Vector3 elbow;
            Vector3 wrist;
            if (finger)
            {
                elbow = upperArm.position + reach * (outward * 0.65f - up * 0.65f + toward * 0.12f);
                wrist = upperArm.position + reach * (toward * 0.45f + outward * 0.15f - up * 0.04f);
            }
            else
            {
                Vector3 contact = strikeTarget - toward * 0.07f + up * 0.045f;
                Vector3 raised = contact + up * 0.34f;
                float down = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.28f, 0.45f, angerProgress));
                float recover = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.53f, 0.86f, angerProgress));
                wrist = Vector3.Lerp(Vector3.Lerp(raised, contact, down), raised, recover);
                elbow = upperArm.position + reach * (outward * 0.45f - up * 0.23f - toward * 0.35f);
                float windup = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.05f, 0.28f, angerProgress));
                float lean = Mathf.Lerp(-4f * windup, 15f, down) * (1f - recover);
                Vector3 leanAxis = Vector3.Cross(up, toward).normalized;
                BendTorso(HumanBodyBones.Spine, leanAxis, lean * 0.65f);
                BendTorso(HumanBodyBones.Chest, leanAxis, lean * 0.35f);
            }
            float weight = ReachEnvelope(angerProgress);
            animator.SetIKPositionWeight(AvatarIKGoal.RightHand, weight);
            animator.SetIKPosition(AvatarIKGoal.RightHand, ClampReach(wrist, reach));
            animator.SetIKHintPositionWeight(AvatarIKHint.RightElbow, weight);
            animator.SetIKHintPosition(AvatarIKHint.RightElbow, elbow);
            Quaternion handAxes = finger
                ? Quaternion.LookRotation(up, toward)
                : Quaternion.LookRotation((toward + Vector3.down * 0.33f).normalized, outward);
            PoseRightHand(handAxes, finger ? HumanBodyBones.RightMiddleProximal : HumanBodyBones.LastBone, weight);
            hasSmoothedTarget = false;
            smoothedWeight = 0f;
            smoothedElbowWeight = 0f;
            animator.SetLookAtWeight(0f);
            smoothedLookWeight = 0f;
            hasSmoothedLookTarget = false;
        }

        private void ApplyInteractionRightHand(float reach)
        {
            HandTarget target = GetInteractionHandTarget(reach);
            bool isShelfSweep = shownState == NpcAnimationState.ShelfSweep;
            Vector3 requested = target.GuideElbow && !isShelfSweep ? KeepWristClearOfTorso(target.Position, reach) : target.Position;
            float blendRate = isShelfSweep ? 28f : 16f;
            float blend = paused ? 0f : 1f - Mathf.Exp(-blendRate * Time.deltaTime);
            Vector3 localTarget = transform.InverseTransformPoint(requested);
            if (!hasSmoothedTarget)
            {
                smoothedTarget = localTarget;
                hasSmoothedTarget = true;
            }

            smoothedTarget = Vector3.Lerp(smoothedTarget, localTarget, blend);
            smoothedWeight = Mathf.Lerp(smoothedWeight, target.Weight, blend);
            if (target.Weight == 0f && smoothedWeight < 0.001f)
            {
                smoothedWeight = 0f;
                hasSmoothedTarget = false;
            }

            animator.SetIKPositionWeight(AvatarIKGoal.RightHand, smoothedWeight);
            // Establish the bend direction early, before the wrist pulls the arm toward the contact.
            float elbowWeight = target.GuideElbow ? Mathf.Clamp01(target.Weight * 2.4f) : 0f;
            smoothedElbowWeight = Mathf.Lerp(smoothedElbowWeight, elbowWeight, blend);
            if (smoothedWeight <= 0f) return;

            Vector3 wrist = ClampReach(transform.TransformPoint(smoothedTarget), reach);
            animator.SetIKPosition(AvatarIKGoal.RightHand, wrist);
            if (smoothedElbowWeight > 0.001f)
                GuideRightElbow(wrist, reach);
            ApplyInteractionGrip(requested);
        }

        private void ApplyInteractionGrip(Vector3 requested)
        {
            switch (shownState)
            {
                case NpcAnimationState.Point:
                    Vector3 aim = (requested - upperArm.position).normalized;
                    Vector3 palmUp = Vector3.ProjectOnPlane(transform.up, aim);
                    if (palmUp.sqrMagnitude < 0.01f)
                        palmUp = Vector3.ProjectOnPlane(transform.forward, aim);
                    PoseRightHand(Quaternion.LookRotation(aim, palmUp), HumanBodyBones.RightIndexProximal, smoothedWeight);
                    break;
                case NpcAnimationState.StopGesture:
                case NpcAnimationState.Surrender:
                case NpcAnimationState.FireRecoil:
                    PoseRightHand(Quaternion.LookRotation(transform.up, -transform.forward),
                        HumanBodyBones.LastBone, smoothedWeight, openPalm: true);
                    break;
                case NpcAnimationState.ShelfSweep:
                {
                    float dirSign = interactionProgress < 0.5f ? -1f : 1f;
                    Vector3 sweepBlade = (transform.forward * 0.85f + transform.right * (dirSign * 0.45f)).normalized;
                    Vector3 palmNormal = (transform.right * dirSign + transform.up * 0.25f).normalized;
                    PoseRightHand(Quaternion.LookRotation(sweepBlade, palmNormal),
                        HumanBodyBones.LastBone, smoothedWeight, openPalm: true);
                    break;
                }
                case NpcAnimationState.StockSlip:
                    bool released = interactionProgress >= NpcMistakeMotion.StockReleaseProgress;
                    float recoil = StockSlipRecoil(interactionProgress);
                    float slip = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.33f, NpcMistakeMotion.StockReleaseProgress, interactionProgress));
                    float relax = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.58f, 0.85f, interactionProgress));
                    Quaternion slipAxes = Quaternion.AngleAxis(recoil * 32f + slip * (1f - relax) * 18f, transform.forward) *
                        Quaternion.LookRotation(transform.forward, transform.up);
                    PoseRightHand(slipAxes, HumanBodyBones.LastBone, smoothedWeight,
                        holdingProp: !released, openPalm: released);
                    break;
                case NpcAnimationState.Stock:
                case NpcAnimationState.CarryTrash:
                case NpcAnimationState.DiscardTrash:
                    float release = shownState == NpcAnimationState.CarryTrash ? 0f :
                        Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.56f, 0.8f, interactionProgress));
                    PoseRightHand(Quaternion.LookRotation(transform.forward, transform.up),
                        HumanBodyBones.LastBone, smoothedWeight * (1f - release), holdingProp: true);
                    break;
            }
        }

        private Vector3 KeepWristClearOfTorso(Vector3 target, float reach)
        {
            Vector3 outward = transform.right;
            Vector3 offset = target - upperArm.position;
            float forward = Vector3.Dot(offset, transform.forward);
            float lateral = Vector3.Dot(offset, outward);
            // Allow a cross-body reach only when the hand is far enough in front of the chest.
            float frontClearance = Mathf.InverseLerp(0.18f * reach, 0.65f * reach, forward);
            float clearance = Mathf.Lerp(-0.06f, -0.6f, frontClearance) * reach;
            return target + outward * Mathf.Max(0f, clearance - lateral);
        }

        private void GuideRightElbow(Vector3 wrist, float reach)
        {
            Vector3 shoulder = upperArm.position;
            Vector3 bend = transform.right * 0.8f - transform.up * 0.32f + transform.forward * 0.14f;
            Vector3 armLine = wrist - shoulder;
            Vector3 hintDirection = Vector3.ProjectOnPlane(bend, armLine).normalized;
            Vector3 hint = Vector3.Lerp(shoulder, wrist, 0.45f) + hintDirection * (reach * 0.56f);
            animator.SetIKHintPositionWeight(AvatarIKHint.RightElbow, smoothedElbowWeight);
            animator.SetIKHintPosition(AvatarIKHint.RightElbow, hint);
        }

        private void ApplyEventLookAndLeftHand()
        {
            bool handsUp = shownState == NpcAnimationState.Surrender;
            bool celebration = shownState == NpcAnimationState.Confetti;
            float progress = interactionProgress;
            if (shownState is NpcAnimationState.Stock or NpcAnimationState.StockSlip)
            {
                Vector3 contact = interactionTarget ?? upperArm.position + transform.forward * 0.5f;
                Vector3 lookAt = contact + Vector3.up * 0.10f;
                if (shownState == NpcAnimationState.StockSlip)
                {
                    float dropped = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.53f, 0.76f, progress));
                    Vector3 lower = transform.position + transform.forward * 0.35f + transform.up * 0.38f;
                    lookAt = Vector3.Lerp(lookAt, lower, dropped);
                }
                animator.SetLookAtPosition(lookAt);
                animator.SetLookAtWeight(0.68f, 0.10f, 0.85f, 0.10f, 0.58f);
            }
            else if (shownState == NpcAnimationState.FireRecoil && interactionTarget.HasValue)
            {
                animator.SetLookAtPosition(interactionTarget.Value);
                animator.SetLookAtWeight(FireRecoilWeight(progress) * 0.75f, 0f, 0.8f);
            }
            else if (shownState is NpcAnimationState.Suspicious or NpcAnimationState.ShelfSweep)
            {
                Vector3 forward = interactionTarget ?? (transform.position + transform.forward * 2f + transform.up * 1.5f);
                Vector3 scan = transform.right * (Mathf.Sin(progress * Mathf.PI * 2f) * 0.45f);
                animator.SetLookAtPosition(forward + scan);
                animator.SetLookAtWeight(0.48f, 0.12f, 0.78f);
            }
            else
                UpdateLookAtIK();

            if (leftUpperArm == null || leftForearm == null || leftHand == null)
                return;

            animator.SetIKRotationWeight(AvatarIKGoal.LeftHand, 0f);
            if (shownState == NpcAnimationState.ShelfSweep)
            {
                // 진상 손님 매대 쓸어버리기: 2연속 광폭 스윕(오른쪽→왼쪽, 왼쪽→오른쪽)에 맞춰 왼팔과 상체 비틀림을 함께 구동
                float env = ShelfSweepEnvelope(progress);
                float sweepAngle = ComputeShelfSweepPhase(progress);
                float leftReach = (Vector3.Distance(leftUpperArm.position, leftForearm.position) +
                                   Vector3.Distance(leftForearm.position, leftHand.position)) * 0.94f;
                Vector3 leftShoulder = leftUpperArm.position;
                float shelfHeightOffset = interactionTarget.HasValue
                    ? Mathf.Clamp(interactionTarget.Value.y - leftShoulder.y, -0.32f, 0.08f)
                    : -0.14f;
                // 왼팔은 오른팔과 합세해 진열대 상품을 넓게 휩쓸며 옆으로 밀어냄
                float leftLateral = Mathf.Lerp(-0.92f, 0.42f, 1f - sweepAngle) * leftReach;
                float leftForward = (0.76f + 0.14f * Mathf.Sin(sweepAngle * Mathf.PI)) * leftReach;
                Vector3 leftTarget = leftShoulder + transform.forward * leftForward +
                                     transform.right * leftLateral + transform.up * shelfHeightOffset;
                animator.SetIKPositionWeight(AvatarIKGoal.LeftHand, env * 0.94f);
                animator.SetIKPosition(AvatarIKGoal.LeftHand, ClampArmReach(leftShoulder, leftTarget, leftReach));

                Vector3 leftElbowHint = leftShoulder - transform.right * (leftReach * 0.58f) - transform.up * (leftReach * 0.22f);
                animator.SetIKHintPositionWeight(AvatarIKHint.LeftElbow, env * 0.85f);
                animator.SetIKHintPosition(AvatarIKHint.LeftElbow, leftElbowHint);

                // 팔 스윕 방향으로 상체(Spine/Chest)를 강하게 비틀고 앞으로 숙여 확실한 쓸어버리기 역동감 부여
                float torsoTwistDeg = Mathf.Lerp(26f, -26f, sweepAngle) * env;
                BendTorso(HumanBodyBones.Spine, transform.up, torsoTwistDeg * 0.55f);
                BendTorso(HumanBodyBones.Chest, transform.up, torsoTwistDeg * 0.45f);
                BendTorso(HumanBodyBones.Spine, transform.right, 13f * env);
                return;
            }

            animator.SetIKHintPositionWeight(AvatarIKHint.LeftElbow, 0f);
            bool escorted = shownState is NpcAnimationState.CuffedIdle or NpcAnimationState.EscortedWalk;
            float weight = escorted ? EscortGripWeight(progress) :
                handsUp || celebration ? RaisedHandWeight(handsUp, progress) : 0f;
            animator.SetIKPositionWeight(AvatarIKGoal.LeftHand, weight);
            if (weight <= 0f)
                return;

            float reach = (Vector3.Distance(leftUpperArm.position, leftForearm.position) +
                           Vector3.Distance(leftForearm.position, leftHand.position)) * 0.9f;
            if (escorted)
            {
                Vector3 wrist = EscortWrist(-transform.right, reach);
                animator.SetIKPosition(AvatarIKGoal.LeftHand,
                    leftUpperArm.position + Vector3.ClampMagnitude(wrist - leftUpperArm.position, reach));
                animator.SetIKHintPositionWeight(AvatarIKHint.LeftElbow, weight);
                animator.SetIKHintPosition(AvatarIKHint.LeftElbow,
                    leftUpperArm.position + reach * (-transform.right * 0.5f - transform.up * 0.42f));
                return;
            }
            Vector3 lift = RaisedHandDirection(handsUp, -transform.right) * reach;
            animator.SetIKPosition(AvatarIKGoal.LeftHand, leftUpperArm.position + lift);
        }

        private void BendTorso(HumanBodyBones joint, Vector3 worldAxis, float angle)
        {
            Transform bone = animator.GetBoneTransform(joint);
            if (bone != null)
                animator.SetBoneLocalRotation(joint,
                    bone.localRotation * Quaternion.AngleAxis(angle, bone.InverseTransformDirection(worldAxis)));
        }

        private bool TryGetPalmAxes(out Vector3 fingers, out Vector3 back)
        {
            fingers = back = Vector3.zero;
            if (rightIndexBase == null || rightLittleBase == null || rightMiddleBase == null) return false;
            fingers = (rightMiddleBase.position - rightHand.position).normalized;
            back = Vector3.Cross(fingers, rightLittleBase.position - rightIndexBase.position).normalized;
            return back != Vector3.zero;
        }

        private void PoseRightHand(Quaternion desiredAxes, HumanBodyBones extendedFinger, float weight,
            bool holdingProp = false, bool openPalm = false)
        {
            if (!TryGetPalmAxes(out Vector3 fingers, out Vector3 back)) return;
            Quaternion currentAxes = Quaternion.LookRotation(fingers, back);
            // The humanoid goal and imported wrist bone can have different local axes.
            Quaternion goal = animator.GetIKRotation(AvatarIKGoal.RightHand);
            animator.SetIKRotationWeight(AvatarIKGoal.RightHand, weight);
            animator.SetIKRotation(AvatarIKGoal.RightHand, desiredAxes * Quaternion.Inverse(currentAxes) * goal);

            for (int i = (int)HumanBodyBones.RightIndexProximal; i <= (int)HumanBodyBones.RightLittleDistal; i++)
            {
                var joint = (HumanBodyBones)i;
                bool extended = openPalm || (i >= (int)extendedFinger && i < (int)extendedFinger + 3);
                Transform bone = animator.GetBoneTransform(joint);
                if (bone == null) continue;
                Vector3 segment = bone.childCount > 0 ? bone.GetChild(0).position - bone.position : bone.position - bone.parent.position;
                Vector3 axis = Vector3.Cross(segment, -back);
                if (axis.sqrMagnitude < 0.000001f) continue;
                int jointIndex = (i - (int)HumanBodyBones.RightIndexProximal) % 3;
                float currentCurl = Vector3.SignedAngle(jointIndex == 0 ? fingers : bone.position - bone.parent.position, segment, axis);
                float desiredCurl = extended ? 0f : jointIndex == 2 ? (holdingProp ? 18f : 35f)
                    : (holdingProp ? 32f : 65f);
                float curl = Mathf.Clamp(desiredCurl - currentCurl, -65f, 65f);
                animator.SetBoneLocalRotation(joint, bone.localRotation *
                    Quaternion.AngleAxis(curl * weight, bone.InverseTransformDirection(axis.normalized)));
            }
        }

        private HandTarget GetInteractionHandTarget(float reach)
        {
            Vector3 shoulder = upperArm.position;
            Vector3 fallback = shoulder + reach * (transform.forward * 0.75f - transform.up * 0.35f);
            Vector3 contact = interactionTarget ?? fallback;
            float progress = interactionProgress;
            switch (shownState)
            {
                case NpcAnimationState.Pickup:
                case NpcAnimationState.Handoff:
                case NpcAnimationState.GroundPickup:
                case NpcAnimationState.CrouchInteract:
                    return new HandTarget(contact, ReachEnvelope(progress), guideElbow: true);
                case NpcAnimationState.ShelfSweep:
                {
                    // 진열대 앞 평면(어깨 전방 0.78*reach)에서 오른쪽(+0.92*reach)↔왼쪽(-0.48*reach)을 2회 강하게 휩쓰는 궤적
                    float env = ShelfSweepEnvelope(progress);
                    float sweepPhase = ComputeShelfSweepPhase(progress);
                    float shelfHeightOffset = interactionTarget.HasValue
                        ? Mathf.Clamp(interactionTarget.Value.y - shoulder.y, -0.32f, 0.08f)
                        : -0.14f;
                    float lateral = Mathf.Lerp(0.92f, -0.48f, sweepPhase) * reach;
                    float forwardDist = (0.76f + 0.16f * Mathf.Sin(sweepPhase * Mathf.PI)) * reach;
                    Vector3 sweepPos = shoulder + transform.forward * forwardDist +
                                       transform.right * lateral + transform.up * shelfHeightOffset;
                    return new HandTarget(sweepPos, env, guideElbow: true);
                }
                case NpcAnimationState.StopGesture:
                    return new HandTarget(shoulder + reach * (transform.forward * 0.65f + transform.up * 0.2f),
                        ReachEnvelope(progress));
                case NpcAnimationState.EscortedWalk:
                case NpcAnimationState.CuffedIdle:
                    return new HandTarget(EscortWrist(transform.right, reach),
                        EscortGripWeight(progress), guideElbow: true);
                case NpcAnimationState.FireRecoil:
                    return new HandTarget(shoulder + reach *
                        (transform.forward * 0.4f + transform.right * 0.32f + transform.up * 0.48f),
                        FireRecoilWeight(progress), guideElbow: true);
                case NpcAnimationState.Surrender:
                case NpcAnimationState.Confetti:
                    bool surrender = shownState == NpcAnimationState.Surrender;
                    return new HandTarget(shoulder + reach * RaisedHandDirection(surrender, transform.right),
                        RaisedHandWeight(surrender, progress));
                case NpcAnimationState.Checkout:
                    float tap = 1f - Mathf.Abs(Mathf.Sin(progress * Mathf.PI * 4f));
                    return new HandTarget(contact + transform.up * (0.055f * tap), ReachEnvelope(progress));
                case NpcAnimationState.CarryTrash:
                    return new HandTarget(TrashCarryPosition(reach), 0.9f);
                case NpcAnimationState.DiscardTrash:
                    float lower = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.12f, 0.58f, progress));
                    float release = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.7f, 0.99f, progress));
                    return new HandTarget(Vector3.Lerp(TrashCarryPosition(reach), contact, lower),
                        Mathf.Lerp(0.9f, 1f, lower) * (1f - release));
                case NpcAnimationState.Stock:
                    float phase = progress > 0f
                        ? progress
                        : Mathf.Repeat(animator.GetCurrentAnimatorStateInfo(BaseLayer).normalizedTime, 1f);
                    return new HandTarget(contact, ReachEnvelope(phase), guideElbow: true);
                case NpcAnimationState.StockSlip:
                    float extend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.05f, NpcMistakeMotion.StockReleaseProgress, progress));
                    float recoil = StockSlipRecoil(progress);
                    Vector3 carry = shoulder + reach * (transform.forward * 0.46f - transform.up * 0.48f);
                    Vector3 slipped = transform.right * 0.22f + transform.up * 0.20f - transform.forward * 0.17f;
                    float releaseWeight = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.67f, 0.98f, progress));
                    return new HandTarget(Vector3.Lerp(carry, contact, extend) + slipped * recoil,
                        0.92f * (1f - releaseWeight), guideElbow: true);
                case NpcAnimationState.Point:
                    Vector3 direction = (interactionTarget ?? (shoulder + transform.forward)) - shoulder;
                    if (direction.sqrMagnitude < 0.0001f)
                        direction = transform.forward;
                    return new HandTarget(shoulder + direction.normalized * reach, 1f);
                default:
                    return new HandTarget(rightHand.position, 0f);
            }
        }

        private Vector3 RaisedHandDirection(bool surrender, Vector3 outward) =>
            transform.up * (surrender ? 0.6f : 0.82f) + outward * 0.43f + transform.forward * 0.22f;

        private static float RaisedHandWeight(bool surrender, float progress) =>
            surrender ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 0.35f, progress)) : ReachEnvelope(progress);

        private static float ShelfSweepEnvelope(float progress) =>
            Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 0.10f, progress)) *
            (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.88f, 1f, progress)));

        // 0..0.5: 오른쪽에서 왼쪽으로 1차 휩쓸기, 0.5..1.0: 왼쪽에서 오른쪽으로 2차 되휩쓸기
        private static float ComputeShelfSweepPhase(float progress)
        {
            if (progress < 0.5f)
            {
                return Mathf.SmoothStep(0f, 1f, progress / 0.5f);
            }
            return 1f - Mathf.SmoothStep(0f, 1f, (progress - 0.5f) / 0.5f);
        }

        private static Vector3 ClampArmReach(Vector3 shoulderPos, Vector3 targetPos, float reach)
        {
            Vector3 offset = targetPos - shoulderPos;
            float mag = offset.magnitude;
            return mag > reach && mag > 0.0001f ? shoulderPos + offset * (reach / mag) : targetPos;
        }

        private Vector3 EscortWrist(Vector3 outward, float reach)
        {
            Vector3 center = leftUpperArm != null
                ? (upperArm.position + leftUpperArm.position) * 0.5f
                : upperArm.position - transform.right * (reach * 0.33f);
            return center + reach * (transform.forward * 0.52f + outward * 0.15f - transform.up * 0.56f);
        }

        private static float EscortGripWeight(float progress) =>
            Mathf.SmoothStep(0f, 0.92f, Mathf.InverseLerp(0f, 0.3f, progress));

        private static float FireRecoilWeight(float progress) =>
            Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 0.22f, progress)) *
            (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.45f, 1f, progress)));

        private static float StockSlipRecoil(float progress) =>
            Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(NpcMistakeMotion.StockReleaseProgress, 0.57f, progress)) *
            (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.57f, 0.82f, progress)));

        private Vector3 TrashCarryPosition(float reach) =>
            upperArm.position + reach * (transform.forward * 0.38f - transform.up * 0.45f);

        private void UpdateLookAtIK()
        {
            Vector3 eyeOrigin = upperArm != null
                ? upperArm.position + transform.up * 0.22f
                : transform.position + transform.up * 1.45f;
            float desiredWeight = 0f;
            float bodyWeight = 0f;
            Vector3 desiredWorldLookTarget = eyeOrigin + transform.forward * 1.6f;

            switch (shownState)
            {
                case NpcAnimationState.Consider:
                {
                    Vector3 baseForward = transform.forward;
                    if (interactionTarget.HasValue)
                    {
                        Vector3 horizontal = Vector3.ProjectOnPlane(interactionTarget.Value - eyeOrigin, transform.up);
                        if (horizontal.sqrMagnitude > 0.0025f)
                            baseForward = horizontal.normalized;
                    }

                    float t = Time.time * 1.35f + lookAtSeed;
                    float yawDeg = Mathf.Sin(t) * 36f;
                    float pitchDeg = Mathf.Sin(t * 0.67f + 0.8f) * 9f;
                    Vector3 scanDir = Quaternion.AngleAxis(yawDeg, transform.up) * baseForward;
                    scanDir = (scanDir + transform.up * Mathf.Sin(pitchDeg * Mathf.Deg2Rad)).normalized;
                    desiredWorldLookTarget = eyeOrigin + scanDir * 1.8f;
                    desiredWeight = 0.95f;
                    bodyWeight = 0.30f;
                    break;
                }
                case NpcAnimationState.RequestCheckout:
                    desiredWorldLookTarget = interactionTarget ?? (eyeOrigin + transform.forward * 1.6f);
                    desiredWeight = 0.85f;
                    bodyWeight = 0.22f;
                    break;
                case NpcAnimationState.Wait:
                case NpcAnimationState.Ask:
                    if (interactionTarget.HasValue)
                    {
                        desiredWorldLookTarget = interactionTarget.Value;
                        desiredWeight = 0.78f;
                        bodyWeight = 0.18f;
                    }
                    break;
            }

            float blend = paused ? 0f : 1f - Mathf.Exp(-8f * Time.deltaTime);
            if (desiredWeight > 0f)
            {
                Vector3 localLook = transform.InverseTransformPoint(desiredWorldLookTarget);
                if (!hasSmoothedLookTarget)
                {
                    smoothedLookTarget = localLook;
                    hasSmoothedLookTarget = true;
                }
                else
                {
                    smoothedLookTarget = Vector3.Lerp(smoothedLookTarget, localLook, blend);
                }
            }

            smoothedLookWeight = Mathf.Lerp(smoothedLookWeight, desiredWeight, blend);
            if (smoothedLookWeight > 0.005f && hasSmoothedLookTarget)
            {
                animator.SetLookAtWeight(smoothedLookWeight, bodyWeight, 0.95f, 1.0f, 0.45f);
                animator.SetLookAtPosition(transform.TransformPoint(smoothedLookTarget));
            }
            else
            {
                smoothedLookWeight = 0f;
                hasSmoothedLookTarget = false;
                animator.SetLookAtWeight(0f);
            }
        }

        private Vector3 ClampReach(Vector3 target, float reach)
        {
            Vector3 shoulder = upperArm.position;
            return shoulder + Vector3.ClampMagnitude(target - shoulder, reach);
        }

        private static float ReachEnvelope(float progress)
        {
            float extend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.05f, 0.43f, progress));
            float release = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.62f, 0.97f, progress));
            return extend * release;
        }
    }
}
