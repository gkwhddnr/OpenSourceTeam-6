using UnityEngine;

namespace OpenSourceTeam6.Customers.Unity
{
    public static class NpcMistakeMotion
    {
        public const float StockSlipSeconds = 2.1f;
        public const float StockReleaseProgress = 0.46f;
        private const float WalkFallLeadSeconds = 0.18f;
        public const float WalkFallDescentSeconds = 0.94f;
        private const float WalkFallKneelSeconds = 0.62f;
        private const float WalkFallRiseSeconds = 1.46f;
        internal const float WalkFallKneelBlendSeconds = 0.30f;
        internal const float WalkFallRiseBlendSeconds = 1.34f;
        public const float WalkFallSeconds = WalkFallLeadSeconds + WalkFallDescentSeconds + WalkFallKneelSeconds + WalkFallRiseSeconds;
        public const float WalkFallStartProgress = WalkFallLeadSeconds / WalkFallSeconds;
        public const float WalkFallImpactProgress = (WalkFallLeadSeconds + 0.71f * WalkFallDescentSeconds) / WalkFallSeconds;
        public const float WalkFallTravel = 0.48f;
        internal const float WalkFallCrouchProgress = (WalkFallLeadSeconds + WalkFallDescentSeconds) / WalkFallSeconds;
        internal const float WalkFallRiseProgress = (WalkFallLeadSeconds + WalkFallDescentSeconds + WalkFallKneelSeconds) / WalkFallSeconds;

        internal static bool CheckFallMeshClearance(float progress)
        {
            return progress * WalkFallSeconds >= 0.52f;
        }

        public static float SampleWalkFallTravel(float progress) =>
            Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(WalkFallStartProgress, WalkFallImpactProgress, progress));

        internal static float FallSupportWeight(float progress, bool hands)
        {
            float sinceKneel = (progress - WalkFallCrouchProgress) * WalkFallSeconds;
            float sinceRise = sinceKneel - WalkFallKneelSeconds;
            float plant = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.03f, WalkFallKneelBlendSeconds, sinceKneel));
            float release = Mathf.SmoothStep(0f, 1f, hands
                ? Mathf.InverseLerp(0.20f, 0.56f, sinceRise)
                : Mathf.InverseLerp(0.05f, 0.88f, sinceRise));
            return plant * (1f - release);
        }

        public static Pose SampleDroppedProduct(Pose release, Vector3 outward, float elapsedSeconds, float restingHeight)
        {
            const float gravity = 9.81f;
            const float bounceSeconds = 0.22f;
            float dropHeight = Mathf.Max(0f, release.position.y - restingHeight);
            float landingTime = Mathf.Sqrt(2f * dropHeight / gravity);
            float falling = Mathf.Clamp(elapsedSeconds, 0f, landingTime);
            float bounce = Mathf.Clamp01((elapsedSeconds - landingTime) / bounceSeconds);
            float hop = Mathf.Min(0.085f, dropHeight * 0.1f) * (4f * bounce * (1f - bounce));
            Vector3 direction = Vector3.ProjectOnPlane(outward, Vector3.up).normalized;

            Vector3 position = release.position + direction * (0.32f * falling + 0.08f * bounce);
            position.y = Mathf.Max(restingHeight, release.position.y - 0.5f * gravity * falling * falling) + hop;
            float tumble = 205f * falling + 44f * bounce;
            Vector3 axis = Vector3.Cross(Vector3.up, direction);
            return new Pose(position, Quaternion.AngleAxis(tumble, axis) * release.rotation);
        }
    }
}
