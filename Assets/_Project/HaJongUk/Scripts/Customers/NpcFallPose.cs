using System.Collections.Generic;
using UnityEngine;

namespace OpenSourceTeam6.Customers.Unity
{
    internal sealed class NpcFallPose
    {
        private static readonly (HumanBodyBones Bone, float Radius)[] FallSupports =
        {
            (HumanBodyBones.Head, 0.16f), (HumanBodyBones.Chest, 0.14f), (HumanBodyBones.Hips, 0.11f),
            (HumanBodyBones.LeftUpperArm, 0.073f), (HumanBodyBones.RightUpperArm, 0.073f),
            (HumanBodyBones.LeftLowerArm, 0.053f), (HumanBodyBones.RightLowerArm, 0.053f),
            (HumanBodyBones.LeftHand, 0.041f), (HumanBodyBones.RightHand, 0.041f),
            (HumanBodyBones.LeftLowerLeg, 0.067f), (HumanBodyBones.RightLowerLeg, 0.067f),
            (HumanBodyBones.LeftFoot, 0.050f), (HumanBodyBones.RightFoot, 0.050f),
            (HumanBodyBones.LeftToes, 0.035f), (HumanBodyBones.RightToes, 0.035f)
        };

        private readonly Animator animator;
        private readonly Transform transform;
        private Transform upperArm, forearm, rightHand;
        private Transform leftUpperArm, leftForearm, leftHand;
        private Transform[] fallSupportBones;
        private Transform fallHips;
        private Transform fallSpine;
        private Vector3 fallOriginHips;
        private SkinnedMeshRenderer[] fallRenderers;
        private Mesh fallContactMesh;
        private List<Vector3> fallContactVertices;
        private bool canLiftFallVisual;
        private float fallVisualLift;
        private float fallVisualLiftedHeight;
        private Vector3? fallLeftPalm;
        private Vector3? fallRightPalm;

        public NpcFallPose(Animator animator)
        {
            this.animator = animator;
            transform = animator.transform;
        }

        public void Apply(float progress)
        {
            if (fallHips == null || progress < NpcMistakeMotion.WalkFallStartProgress) return;

            float floorHeight = transform.position.y;
            float handWeight = NpcMistakeMotion.FallSupportWeight(progress, hands: true);
            KeepFallingBodyAboveFloor(progress);
            if (handWeight <= 0f) return;

            PrepareFallHandSupport(floorHeight, handWeight);
            PlantFallHands(floorHeight, handWeight);
            LiftFallVisual(RequiredMeshClearance(floorHeight + 0.004f));
        }

        public void Release()
        {
            if (fallContactMesh != null) UnityEngine.Object.Destroy(fallContactMesh);
        }

        public void Begin()
        {
            fallLeftPalm = null;
            fallRightPalm = null;
            if (!animator.isHuman || animator.avatar == null || !animator.avatar.isValid) return;
            if (fallHips == null || fallSupportBones == null || fallSupportBones.Length != FallSupports.Length)
            {
                fallSupportBones = new Transform[FallSupports.Length];
                for (int i = 0; i < FallSupports.Length; i++)
                    fallSupportBones[i] = animator.GetBoneTransform(FallSupports[i].Bone);
                fallHips = animator.GetBoneTransform(HumanBodyBones.Hips);
                fallSpine = animator.GetBoneTransform(HumanBodyBones.Spine);
                upperArm = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
                forearm = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
                rightHand = animator.GetBoneTransform(HumanBodyBones.RightHand);
                leftUpperArm = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                leftForearm = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                leftHand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
            }
            if (fallHips != null) fallOriginHips = transform.InverseTransformPoint(fallHips.position);
            fallRenderers = transform.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            canLiftFallVisual = CanLiftFallVisual();
        }

        private bool CanLiftFallVisual()
        {
            // Imported visuals keep their disabled vendor controls in both the preview and the runtime visual slot.
            if (transform.TryGetComponent<UnityEngine.AI.NavMeshAgent>(out var agent) && agent.isActiveAndEnabled ||
                transform.TryGetComponent<CharacterController>(out var controller) && controller.enabled ||
                transform.GetComponent<NpcEmployeeAnimation>() != null)
                return false;

            if (!transform.TryGetComponent<Rigidbody>(out var body)) return true;
            if (!body.isKinematic) return false;
            foreach (Collider collider in transform.GetComponentsInChildren<Collider>(true))
                if (collider.enabled && collider.attachedRigidbody == body) return false;
            return true;
        }

        private void KeepFallingBodyAboveFloor(float progress)
        {
            if (fallHips == null) return;

            float modelScale = animator.humanScale;
            float lift = 0f;
            for (int i = 0; i < FallSupports.Length; i++)
            {
                Transform bone = fallSupportBones[i];
                if (bone != null)
                    lift = Mathf.Max(lift, transform.position.y + FallSupports[i].Radius * modelScale - bone.position.y);
            }

            // A foot can still cut through the floor as the crouch blends into the standing clip.
            if (NpcMistakeMotion.CheckFallMeshClearance(progress))
                lift = Mathf.Max(lift, RequiredMeshClearance(transform.position.y + 0.004f));

            // Keep the clip on the spot while allowing a short forward weight shift at impact.
            Vector3 drift = Vector3.ProjectOnPlane(fallHips.position - transform.TransformPoint(fallOriginHips), Vector3.up);
            Vector3 correction = Vector3.ClampMagnitude(drift, 0.24f * modelScale) - drift;
            fallHips.position += correction;
            LiftFallVisual(lift);
        }

        private void LiftFallVisual(float lift)
        {
            if (lift <= 0f) return;
            if (canLiftFallVisual)
            {
                // Lift the rendered rig as a unit so every attached mesh follows the floor correction.
                transform.position += Vector3.up * lift;
                fallVisualLift += lift;
                fallVisualLiftedHeight = transform.localPosition.y;
            }
            else
                fallHips.position += Vector3.up * lift;
        }

        public void RestoreVisualHeight()
        {
            if (fallVisualLift <= 0f) return;
            if (Mathf.Abs(transform.localPosition.y - fallVisualLiftedHeight) < 0.001f)
                transform.position -= Vector3.up * fallVisualLift;
            fallVisualLift = 0f;
        }

        private float RequiredMeshClearance(float floorHeight)
        {
            if (fallContactMesh == null)
                fallContactMesh = new Mesh { name = "Fall contact sample", hideFlags = HideFlags.HideAndDontSave };
            fallContactVertices ??= new List<Vector3>();
            float lift = 0f;
            float maxMeshLift = 0.55f * animator.humanScale;
            foreach (SkinnedMeshRenderer renderer in fallRenderers)
            {
                if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy || renderer.sharedMesh == null)
                    continue;
                // Compensate for the renderer scale during baking so localToWorld applies it once.
                renderer.BakeMesh(fallContactMesh, useScale: true);
                fallContactMesh.GetVertices(fallContactVertices);
                Vector4 worldHeight = renderer.transform.localToWorldMatrix.GetRow(1);
                float rendererLift = 0f;
                foreach (Vector3 vertex in fallContactVertices)
                {
                    float height = worldHeight.x * vertex.x + worldHeight.y * vertex.y + worldHeight.z * vertex.z + worldHeight.w;
                    rendererLift = Mathf.Max(rendererLift, floorHeight - height);
                }
                if (rendererLift <= maxMeshLift) lift = Mathf.Max(lift, rendererLift);
            }
            return lift;
        }

        private void PrepareFallHandSupport(float floorHeight, float weight)
        {
            if (fallSpine == null || leftUpperArm == null || upperArm == null || leftForearm == null || forearm == null ||
                leftHand == null || rightHand == null) return;

            // The kneel clip favors one side. Bring the shoulders into reach of both contacts.
            Vector3 shoulderLine = Vector3.ProjectOnPlane(upperArm.position - leftUpperArm.position, transform.forward);
            float roll = Vector3.SignedAngle(shoulderLine, transform.right, transform.forward);
            fallSpine.rotation = Quaternion.AngleAxis(Mathf.Clamp(roll, -40f, 40f) * weight, transform.forward) * fallSpine.rotation;

            float rightReach = Vector3.Distance(upperArm.position, forearm.position) + Vector3.Distance(forearm.position, rightHand.position);
            float leftReach = Vector3.Distance(leftUpperArm.position, leftForearm.position) + Vector3.Distance(leftForearm.position, leftHand.position);
            Vector3 shoulders = (upperArm.position + leftUpperArm.position) * 0.5f;
            float higherSide = Mathf.Abs(upperArm.position.y - leftUpperArm.position.y) * 0.5f;
            float shoulderHeight = floorHeight + 0.05f * animator.humanScale + Mathf.Min(rightReach, leftReach) * 0.93f - higherSide;
            Vector3 offset = shoulders - fallSpine.position;
            float vertical = offset.y;
            float forward = Vector3.Dot(offset, transform.forward);
            float radius = Mathf.Sqrt(vertical * vertical + forward * forward);
            if (shoulders.y <= shoulderHeight || radius < 0.01f) return;

            float current = Mathf.Atan2(forward, vertical);
            float target = Mathf.Acos(Mathf.Clamp((shoulderHeight - fallSpine.position.y) / radius, -1f, 1f));
            float pitch = Mathf.Clamp((target - current) * Mathf.Rad2Deg, 0f, 42f);
            fallSpine.rotation = Quaternion.AngleAxis(pitch * weight, transform.right) * fallSpine.rotation;
        }

        private void PlantFallHands(float floorHeight, float weight)
        {
            PlantFallHand(upperArm, forearm, rightHand, floorHeight, transform.right, weight, ref fallRightPalm, isRight: true);
            PlantFallHand(leftUpperArm, leftForearm, leftHand, floorHeight, -transform.right, weight, ref fallLeftPalm, isRight: false);
        }

        private void PlantFallHand(Transform shoulder, Transform elbow, Transform wrist, float floorHeight,
            Vector3 outward, float weight, ref Vector3? plantedPalm, bool isRight)
        {
            if (shoulder == null || elbow == null || wrist == null) return;

            // Solve after the floor correction so a visual lift cannot pull the palms off their contacts.
            float scale = animator.humanScale;
            Vector3 palm = shoulder.position + (transform.forward * 0.09f + outward * 0.09f) * scale;
            palm.y = floorHeight + 0.050f * scale;
            if (weight >= 0.999f) plantedPalm ??= palm;
            Vector3 poseWrist = Vector3.Lerp(wrist.position, plantedPalm ?? palm, weight);
            Vector3 upper = elbow.position - shoulder.position;
            Vector3 lower = wrist.position - elbow.position;
            float upperLength = upper.magnitude;
            float lowerLength = lower.magnitude;
            if (upperLength < 0.01f || lowerLength < 0.01f) return;

            Vector3 arm = poseWrist - shoulder.position;
            float distance = Mathf.Clamp(arm.magnitude, Mathf.Abs(upperLength - lowerLength) + 0.001f,
                (upperLength + lowerLength) * 0.99f);
            Vector3 axis = arm.normalized;
            if (axis == Vector3.zero) return;

            Vector3 animatedBend = Vector3.ProjectOnPlane(upper, axis).normalized;
            Vector3 plantedBend = Vector3.ProjectOnPlane(outward - transform.forward * 0.52f, axis).normalized;
            Vector3 bend = Vector3.Slerp(animatedBend, plantedBend, weight).normalized;
            float along = (upperLength * upperLength + distance * distance - lowerLength * lowerLength) / (2f * distance);
            float sideways = Mathf.Sqrt(Mathf.Max(0f, upperLength * upperLength - along * along));
            Vector3 bentUpper = axis * along + bend * sideways;
            Vector3 contact = shoulder.position + axis * distance;
            shoulder.rotation = Quaternion.FromToRotation(upper, bentUpper) * shoulder.rotation;
            elbow.rotation = Quaternion.FromToRotation(wrist.position - elbow.position, contact - elbow.position) * elbow.rotation;

            var middle = isRight ? HumanBodyBones.RightMiddleProximal : HumanBodyBones.LeftMiddleProximal;
            var index = isRight ? HumanBodyBones.RightIndexProximal : HumanBodyBones.LeftIndexProximal;
            var little = isRight ? HumanBodyBones.RightLittleProximal : HumanBodyBones.LeftLittleProximal;
            Vector3 fingers = BoneDirection(wrist, middle);
            Vector3 across = BoneDirection(wrist, little) - BoneDirection(wrist, index);
            Vector3 back = Vector3.Cross(fingers, isRight ? across : -across);
            if (back.sqrMagnitude > 0.000001f)
            {
                Quaternion handAxes = Quaternion.LookRotation(fingers, back);
                Quaternion floorPalm = Quaternion.LookRotation(transform.forward, Vector3.up);
                wrist.rotation = Quaternion.Slerp(Quaternion.identity, floorPalm * Quaternion.Inverse(handAxes), weight) * wrist.rotation;
            }
        }

        private Vector3 BoneDirection(Transform origin, HumanBodyBones bone)
        {
            Transform other = animator.GetBoneTransform(bone);
            return other != null ? other.position - origin.position : Vector3.zero;
        }

        public void ApplyRecoveryIK(float progress)
        {
            float weight = NpcMistakeMotion.FallSupportWeight(progress, hands: false);
            animator.SetIKPositionWeight(AvatarIKGoal.LeftHand, 0f);
            animator.SetIKPositionWeight(AvatarIKGoal.RightHand, 0f);
            animator.SetIKPositionWeight(AvatarIKGoal.LeftFoot, weight);
            animator.SetIKPositionWeight(AvatarIKGoal.RightFoot, weight);
            if (weight <= 0f) return;

            // Keep a low, forward-leaning support pose before shifting weight back onto the legs.
            animator.bodyPosition += (transform.forward * 0.07f - Vector3.up * 0.30f) * (animator.humanScale * weight);
            BendTorso(HumanBodyBones.Spine, transform.right, 47f * weight);
            BendTorso(HumanBodyBones.Chest, transform.right, 17f * weight);
            float floorHeight = transform.position.y + 0.075f * animator.humanScale;
            PinRecoveryFoot(AvatarIKGoal.LeftFoot, floorHeight);
            PinRecoveryFoot(AvatarIKGoal.RightFoot, floorHeight);
        }

        private void PinRecoveryFoot(AvatarIKGoal foot, float height)
        {
            Vector3 position = animator.GetIKPosition(foot);
            position.y = height;
            animator.SetIKPosition(foot, position);
        }

        private void BendTorso(HumanBodyBones joint, Vector3 worldAxis, float angle)
        {
            Transform bone = animator.GetBoneTransform(joint);
            if (bone != null)
                animator.SetBoneLocalRotation(joint,
                    bone.localRotation * Quaternion.AngleAxis(angle, bone.InverseTransformDirection(worldAxis)));
        }
    }
}
