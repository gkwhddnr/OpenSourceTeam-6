using OpenSourceTeam6.Customers.Unity;
using UnityEngine;

namespace OpenSourceTeam6.Customers.Demo
{
    public sealed class EscortHandcuffs
    {
        private const float Radius = 0.049f;
        private const int RingSegments = 28;
        private readonly GameObject root;
        private readonly Material metal;
        private readonly Transform leftWrist;
        private readonly Transform rightWrist;
        private readonly Transform leftForearm;
        private readonly Transform rightForearm;
        private readonly LineRenderer leftLoop;
        private readonly LineRenderer rightLoop;
        private readonly LineRenderer chain;

        public EscortHandcuffs(Transform parent, NpcCharacterAnimation wearer)
        {
            Animator rig = wearer.GetComponent<Animator>();
            if (!rig.isHuman || rig.avatar == null || !rig.avatar.isValid) return;

            leftWrist = rig.GetBoneTransform(HumanBodyBones.LeftHand);
            rightWrist = rig.GetBoneTransform(HumanBodyBones.RightHand);
            leftForearm = rig.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            rightForearm = rig.GetBoneTransform(HumanBodyBones.RightLowerArm);
            if (leftWrist == null || rightWrist == null || leftForearm == null || rightForearm == null) return;

            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) return;
            metal = new Material(shader) { name = "Preview handcuff steel", color = new Color(0.68f, 0.74f, 0.79f) };
            metal.SetFloat("_Metallic", 0.48f);
            metal.SetFloat("_Smoothness", 0.62f);

            root = new GameObject("Handcuffs");
            root.transform.SetParent(parent, false);
            leftLoop = CreateRing("Left cuff");
            rightLoop = CreateRing("Right cuff");
            chain = CreateLine("Cuff chain", 3, 0.013f);
            chain.useWorldSpace = true;
            root.SetActive(false);
        }

        public void SetVisible(bool visible)
        {
            if (root != null && root.activeSelf != visible) root.SetActive(visible);
        }

        public void UpdatePose()
        {
            if (root == null || !root.activeInHierarchy) return;
            AlignRing(leftLoop.transform, leftForearm, leftWrist);
            AlignRing(rightLoop.transform, rightForearm, rightWrist);

            Vector3 between = rightLoop.transform.position - leftLoop.transform.position;
            Vector3 start = InnerEdge(leftLoop.transform, between);
            Vector3 end = InnerEdge(rightLoop.transform, -between);
            chain.SetPosition(0, start);
            chain.SetPosition(1, (start + end) * 0.5f - Vector3.up * 0.016f);
            chain.SetPosition(2, end);
        }

        public void Release()
        {
            if (root != null) Object.Destroy(root);
            if (metal != null) Object.Destroy(metal);
        }

        private LineRenderer CreateRing(string name)
        {
            LineRenderer ring = CreateLine(name, RingSegments, 0.024f);
            ring.loop = true;
            for (int i = 0; i < RingSegments; i++)
            {
                float angle = (2f * Mathf.PI / RingSegments) * i;
                ring.SetPosition(i, new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f) * Radius);
            }
            return ring;
        }

        private LineRenderer CreateLine(string name, int pointCount, float width)
        {
            LineRenderer line = new GameObject(name).AddComponent<LineRenderer>();
            line.transform.SetParent(root.transform, false);
            line.useWorldSpace = false;
            line.positionCount = pointCount;
            line.widthMultiplier = width;
            line.numCornerVertices = 3;
            line.numCapVertices = 3;
            line.generateLightingData = true;
            line.sharedMaterial = metal;
            return line;
        }

        private static void AlignRing(Transform ring, Transform forearm, Transform wrist)
        {
            Vector3 axis = (wrist.position - forearm.position).normalized;
            if (axis.sqrMagnitude < 0.01f) axis = wrist.forward;
            Vector3 up = Mathf.Abs(Vector3.Dot(axis, Vector3.up)) < 0.95f ? Vector3.up : wrist.right;
            ring.SetPositionAndRotation(Vector3.Lerp(wrist.position, forearm.position, 0.10f),
                Quaternion.LookRotation(axis, up));
        }

        private static Vector3 InnerEdge(Transform ring, Vector3 towardOtherCuff)
        {
            Vector3 inPlane = Vector3.ProjectOnPlane(towardOtherCuff, ring.forward).normalized;
            return ring.position + inPlane * Radius;
        }
    }
}
