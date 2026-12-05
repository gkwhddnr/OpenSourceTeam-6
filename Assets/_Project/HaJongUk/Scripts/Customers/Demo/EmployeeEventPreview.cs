using OpenSourceTeam6.Customers.Unity;
using UnityEngine;

namespace OpenSourceTeam6.Customers.Demo
{
    // Dedicated staging for the preview. Gameplay owns the event state and character movement.
    internal sealed class EmployeeEventPreview
    {
        public const float EscortSeconds = 8.1f;
        public const float FireSeconds = 6.2f;

        private const float ApproachEnd = 1.5f;
        private const float SurrenderEnd = 2.8f;
        private const float CuffReachStart = 3.13f;
        private const float CuffsClose = 3.7f;
        private const float TurnStart = 4.35f;
        private const float EscortStart = 5.0f;
        private const float FireCue = 2.7f;
        private const float EscapeStart = 4.2f;

        private static readonly Quaternion TowardExit = Quaternion.LookRotation(Vector3.right);
        private readonly Transform root;
        private readonly NpcCharacterAnimation employee;
        private readonly NpcCharacterAnimation officer;
        private readonly NpcCharacterAnimation suspect;
        private readonly GameObject officerRoot;
        private readonly GameObject suspectRoot;
        private readonly Pose home;
        private EscortHandcuffs handcuffs;
        private Light fireLight;
        private Transform[] embers;
        private Material emberMaterial;

        public EmployeeEventPreview(Transform root, NpcCharacterAnimation employee, Pose home,
            NpcCharacterRoster roster)
        {
            this.root = root;
            this.employee = employee;
            this.home = home;
            officer = SpawnRole(roster, NpcSpecialRole.Police, out officerRoot);
            suspect = SpawnRole(roster, NpcSpecialRole.Arsonist, out suspectRoot);
        }

        public bool HasEscortCast => officer != null && suspect != null;
        public NpcAnimationState State { get; private set; }
        public string StepLabel { get; private set; }

        public void Begin(bool escort)
        {
            if (officerRoot != null) officerRoot.SetActive(escort);
            if (suspectRoot != null) suspectRoot.SetActive(escort);
            if (escort)
            {
                handcuffs ??= new EscortHandcuffs(root, suspect);
                handcuffs.SetVisible(false);
                officer.Replay(NpcAnimationState.Walk);
                suspect.Replay(NpcAnimationState.Suspicious);
                return;
            }

            employee.Replay(NpcAnimationState.Walk);
            if (fireLight == null) CreateFireEffects();
            SampleFireEffects(0f);
        }

        public void SetPaused(bool paused)
        {
            if (officer != null && officer.isActiveAndEnabled) officer.SetPaused(paused);
            if (suspect != null && suspect.isActiveAndEnabled) suspect.SetPaused(paused);
        }

        public void Hide()
        {
            SetPaused(false);
            if (officerRoot != null) officerRoot.SetActive(false);
            if (suspectRoot != null) suspectRoot.SetActive(false);
            handcuffs?.SetVisible(false);
            if (fireLight != null) SampleFireEffects(0f);
        }

        public void UpdateEscortProps() => handcuffs?.UpdatePose();

        public void Release()
        {
            handcuffs?.Release();
            if (emberMaterial != null) Object.Destroy(emberMaterial);
        }

        public void SampleEscort(float seconds)
        {
            Vector3 officerStop = home.position + new Vector3(-0.68f, 0f, 0.07f);
            Vector3 suspectStop = home.position + new Vector3(0.45f, 0f, 0.02f);
            Vector3 officerStart = officerStop + new Vector3(-1.45f, 0f, 0.62f);
            Vector3 officerAtCuffs = officerStop + new Vector3(0.35f, 0f, 0.11f);
            Quaternion officerFacing = Face(officerStop, suspectStop);
            Quaternion suspectFacing = Face(suspectStop, officerStop);
            handcuffs.SetVisible(seconds >= CuffsClose);
            if (seconds < ApproachEnd)
            {
                float progress = Phase(seconds, 0f, ApproachEnd);
                Vector3 position = Vector3.Lerp(officerStart, officerStop, progress);
                Quaternion heading = Quaternion.Slerp(Face(officerStart, officerStop), officerFacing, Ease(progress));
                Apply(officer, position, heading, NpcAnimationState.Walk);
                Apply(suspect, suspectStop, suspectFacing, NpcAnimationState.Suspicious, Head(position), progress);
                State = NpcAnimationState.Walk;
                StepLabel = "Officer approaches";
            }
            else if (seconds < SurrenderEnd)
            {
                float progress = Phase(seconds, ApproachEnd, SurrenderEnd);
                Apply(officer, officerStop, officerFacing, NpcAnimationState.StopGesture, Head(suspectStop),
                    Mathf.Min(progress, 0.58f));
                Apply(suspect, suspectStop, suspectFacing, NpcAnimationState.Surrender, Head(officerStop), progress);
                State = NpcAnimationState.Surrender;
                StepLabel = "Stop signal and surrender";
            }
            else if (seconds < TurnStart)
            {
                float step = Phase(seconds, SurrenderEnd, CuffReachStart);
                float reach = Phase(seconds, CuffReachStart, TurnStart);
                Vector3 position = Vector3.Lerp(officerStop, officerAtCuffs, step);
                Vector3 contact = suspectStop + suspectFacing * new Vector3(0f, 1.00f, 0.24f);
                Apply(suspect, suspectStop, suspectFacing, NpcAnimationState.CuffedIdle,
                    progress: Phase(seconds, SurrenderEnd, TurnStart));
                Apply(officer, position, Face(position, suspectStop),
                    step < 1f ? NpcAnimationState.Walk : NpcAnimationState.Handoff, contact, reach);
                State = NpcAnimationState.CuffedIdle;
                StepLabel = seconds < CuffsClose ? "Officer reaches for the suspect's wrists" : "Handcuffs secured";
            }
            else
            {
                float turn = Ease(Phase(seconds, TurnStart, EscortStart));
                float travel = Phase(seconds, EscortStart, EscortSeconds) * 2.95f;
                Vector3 officerPosition = officerAtCuffs + new Vector3(travel - 0.13f * turn, 0f, 0.38f * turn);
                Vector3 suspectPosition = suspectStop + Vector3.right * travel;
                Quaternion officerHeading = Quaternion.Slerp(Face(officerAtCuffs, suspectStop), TowardExit, turn);
                Quaternion suspectHeading = Quaternion.Slerp(suspectFacing, TowardExit, turn);
                bool walking = seconds >= EscortStart;
                Apply(officer, officerPosition, officerHeading, walking ? NpcAnimationState.Walk : NpcAnimationState.Point,
                    Head(suspectStop + Vector3.right * 2f));
                NpcAnimationState suspectState = walking ? NpcAnimationState.EscortedWalk : NpcAnimationState.CuffedIdle;
                Apply(suspect, suspectPosition, suspectHeading, suspectState, progress: 1f);
                State = suspectState;
                StepLabel = walking ? "Officer escorts suspect out" : "Officer directs suspect to the exit";
            }
        }

        public void SampleFire(float seconds)
        {
            Vector3 stage = home.position;
            Vector3 start = stage + new Vector3(-1.02f, 0f, 0.12f);
            Vector3 cue = stage + new Vector3(0.52f, 0.78f, 0.38f);
            Quaternion faceCue = Face(stage, cue);
            if (seconds < 1.2f)
            {
                float progress = Phase(seconds, 0f, 1.2f);
                Apply(employee, Vector3.Lerp(start, stage, progress), Face(start, stage), NpcAnimationState.Walk);
                State = NpcAnimationState.Walk;
                StepLabel = "Employee approaches the storefront";
            }
            else if (seconds < 2.05f)
            {
                float progress = Phase(seconds, 1.2f, 2.05f);
                Apply(employee, stage, Quaternion.Slerp(Face(start, stage), faceCue, Ease(progress)),
                    NpcAnimationState.Suspicious, cue + Vector3.up * 0.58f, progress);
                State = NpcAnimationState.Suspicious;
                StepLabel = "Employee hesitates and looks around";
            }
            else if (seconds < FireCue)
            {
                float progress = Phase(seconds, 2.05f, FireCue);
                Apply(employee, stage, faceCue, NpcAnimationState.Warn, cue, progress);
                State = NpcAnimationState.Warn;
                StepLabel = "Employee makes a final gesture";
            }
            else if (seconds < EscapeStart)
            {
                float progress = Phase(seconds, FireCue, EscapeStart);
                Vector3 position = stage - (faceCue * Vector3.forward) * (0.26f * Ease(progress));
                Apply(employee, position, faceCue, NpcAnimationState.FireRecoil, cue + Vector3.up * 0.5f, progress);
                State = NpcAnimationState.FireRecoil;
                StepLabel = "Employee recoils from the flare";
            }
            else
            {
                float progress = Phase(seconds, EscapeStart, FireSeconds);
                Vector3 escape = new Vector3(-0.96f, 0f, -0.28f);
                Vector3 position = stage - (faceCue * Vector3.forward) * 0.26f + escape * (4.1f * progress);
                Quaternion heading = Quaternion.Slerp(faceCue, Quaternion.LookRotation(escape), Ease(Mathf.Clamp01(progress * 5f)));
                Apply(employee, position, heading, NpcAnimationState.Run);
                State = NpcAnimationState.Run;
                StepLabel = "Employee runs out of frame";
            }
            SampleFireEffects(seconds);
        }

        private NpcCharacterAnimation SpawnRole(NpcCharacterRoster roster, NpcSpecialRole role, out GameObject holder)
        {
            holder = null;
            if (roster == null || !roster.HasSpecialRole(role)) return null;
            holder = new GameObject(role.ToString());
            holder.transform.SetParent(root, false);
            holder.SetActive(false);
            NpcCharacterAnimation animation = roster.ApplySpecial(holder.transform, null, role);
            if (animation != null) return animation;
            Object.Destroy(holder);
            holder = null;
            return null;
        }

        private void CreateFireEffects()
        {
            fireLight = new GameObject("Storefront fire glow").AddComponent<Light>();
            fireLight.transform.SetParent(root, false);
            fireLight.transform.position = home.position + new Vector3(1.11f, 0.90f, 0.62f);
            fireLight.color = new Color(1f, 0.34f, 0.09f);
            fireLight.range = 4.3f;
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) return;

            emberMaterial = new Material(shader) { color = new Color(1f, 0.45f, 0.12f) };
            embers = new Transform[14];
            for (int i = 0; i < embers.Length; i++)
            {
                var ember = GameObject.CreatePrimitive(PrimitiveType.Cube);
                ember.name = "Ember " + (i + 1);
                ember.transform.SetParent(fireLight.transform, false);
                ember.GetComponent<Renderer>().sharedMaterial = emberMaterial;
                Collider collider = ember.GetComponent<Collider>();
                collider.enabled = false;
                Object.Destroy(collider);
                embers[i] = ember.transform;
            }
        }

        private void SampleFireEffects(float seconds)
        {
            float age = Mathf.Max(0f, seconds - FireCue);
            float reveal = Ease(Phase(age, 0f, 0.30f));
            float flash = 1f - Phase(age, 0f, 0.68f);
            float flicker = Mathf.PerlinNoise(age * 8f, 0.37f);
            fireLight.intensity = reveal * (2.6f + flash * 5.2f + flicker * 2.2f);
            if (embers == null) return;
            for (int i = 0; i < embers.Length; i++)
            {
                float delay = i * 0.043f;
                bool visible = age > delay;
                Transform ember = embers[i];
                ember.gameObject.SetActive(visible);
                if (!visible) continue;
                float life = Mathf.Repeat((age - delay) / (0.8f + i % 5 * 0.19f), 1f);
                float angle = i * 2.39996f + life * 0.7f;
                float spread = 0.12f + life * 0.50f;
                ember.localPosition = new Vector3(Mathf.Sin(angle) * spread, -0.63f + life * 1.91f,
                    Mathf.Cos(angle) * spread * 0.58f);
                float size = reveal * (1f - life) * (0.025f + i % 4 * 0.012f);
                ember.localScale = new Vector3(size, size * 1.6f, size);
                ember.localRotation = Quaternion.Euler(angle * 32f, life * 180f, angle * 77f);
            }
        }

        private static void Apply(NpcCharacterAnimation animation, Vector3 position, Quaternion rotation,
            NpcAnimationState state, Vector3? target = null, float progress = 0f)
        {
            animation.transform.SetPositionAndRotation(position, rotation);
            animation.Show(state, target, progress);
        }

        private static Vector3 Head(Vector3 position) => position + Vector3.up * 1.36f;
        private static Quaternion Face(Vector3 from, Vector3 to) =>
            Quaternion.LookRotation(Vector3.ProjectOnPlane(to - from, Vector3.up));
        private static float Phase(float time, float start, float end) => Mathf.InverseLerp(start, end, time);
        private static float Ease(float progress) => Mathf.SmoothStep(0f, 1f, progress);
    }
}
