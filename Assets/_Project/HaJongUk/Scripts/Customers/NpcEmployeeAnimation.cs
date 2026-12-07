using System;
using UnityEngine;
using UnityEngine.AI;

namespace OpenSourceTeam6.Customers.Unity
{
    [DisallowMultipleComponent]
    public sealed class NpcEmployeeAnimation : MonoBehaviour
    {
        private struct EventPlayback
        {
            public readonly NpcAnimationState State;
            public readonly Vector3? Target;
            private readonly float duration;
            private float elapsed;

            public EventPlayback(NpcAnimationState state, Vector3? target, float duration)
            {
                State = state;
                Target = target;
                this.duration = duration;
                elapsed = 0f;
            }

            public float Progress => elapsed / duration;
            public bool IsComplete => elapsed >= duration;

            public void Advance(float deltaTime) => elapsed += deltaTime;
        }

        [SerializeField] private NpcCharacterAnimation presenter;
        [SerializeField] private NpcCharacterRoster characterRoster;
        [SerializeField] private GameObject employeeIdentifierPrefab;
        [SerializeField] private Renderer placeholderRenderer;
        [SerializeField] private Transform stockTarget;
        [SerializeField] private Transform pointTarget;
        [SerializeField] private Transform registerTarget;
        [SerializeField] private Transform seatAnchor;
        [SerializeField] private Transform trashTarget;
        [SerializeField] private GameObject trashPreview;
        [SerializeField] private GameObject stockPreview;
        [SerializeField] private GameObject broomPreview;
        [SerializeField, Min(0.1f)] private float workCycleSeconds = 2f;
        [Header("직원 실수")]
        [SerializeField, Range(0f, 1f)] private float stockSlipChance = 0.08f;
        [SerializeField, Range(0f, 1f)] private float walkingFallChance = 0.05f;
        [SerializeField, Min(0.25f)] private float walkingFallCheckSeconds = 2f;
        [SerializeField, Range(0f, 100f)] private float walkingFallStress = 8f;

        private float cycleElapsed;
        private bool paused;
        private bool previewTrashWalk;
        private Vector3 trashPreviewDestination;
        private bool stockOnce;
        private Transform pointOnceTarget;
        private Renderer stockPropRenderer;
        private Renderer trashPropRenderer;
        private GameObject employeeIdentifier;
        private EventPlayback? activeEvent;
        private float walkingSeconds;
        private NavMeshAgent fallAgent;
        private Vector3 fallStart;
        private Vector3 fallEnd;
        private GameObject stockSlipFallback;
        private Pose? stockSlipRelease;
        private NpcStockPlacement? stockPlacement;
        private Renderer placementProp;
        private bool ownsRuntimeBroomPreview;
        private bool triedRuntimeBroomLoad;
        private (AngerGesture Gesture, float Progress, Vector3 Target) lastAnger;
        private const float CheckoutSeconds = 0.75f;
        private const float TrashSeconds = 1.25f;
        private const float TrashReleasePhase = 0.68f;

        public NpcAnimationState CurrentState { get; private set; } = NpcAnimationState.Idle;
        public bool IsAngerGestureActive => presenter != null && presenter.IsAngerGestureActive;
        public Transform RegisterTarget => registerTarget;
        public void SetRegisterTarget(Transform target) => registerTarget = target;
        public bool IsPlayingEvent => activeEvent.HasValue;
        public bool IsPlayingWalkingFall => activeEvent?.State == NpcAnimationState.WalkFall;
        public bool IsCleaningDiningBin => activeEvent?.State == NpcAnimationState.Clean;
        public event Action CheckoutAnimationFinished;
        public event Action<float> WalkingFallImpacted;
        public event Action DiningBinCleaningFinished;

        private void Awake()
        {
            if (stockPreview != null) stockPropRenderer = stockPreview.GetComponent<Renderer>();
            if (trashPreview != null) trashPropRenderer = trashPreview.GetComponent<Renderer>();
            if (presenter == null)
                presenter = GetComponentInChildren<NpcCharacterAnimation>();
            if (characterRoster != null)
                presenter = characterRoster.ApplyRandom(transform, presenter);
            if (presenter != null && placeholderRenderer != null)
                placeholderRenderer.enabled = false;
            AttachEmployeeIdentifier();
        }

        private void AttachEmployeeIdentifier()
        {
            if (presenter == null || employeeIdentifierPrefab == null)
                return;

            var animator = presenter.GetComponent<Animator>();
            if (animator == null || !animator.isHuman)
                return;

            Transform chest = animator.GetBoneTransform(HumanBodyBones.Chest);
            if (chest == null)
                chest = animator.GetBoneTransform(HumanBodyBones.Spine);
            if (chest == null)
                return;

            var marker = Instantiate(employeeIdentifierPrefab, chest, false);
            marker.name = "Employee identifier";
            marker.transform.SetPositionAndRotation(
                chest.position + presenter.transform.forward * 0.12f, presenter.transform.rotation);
            employeeIdentifier = marker;
        }

        public void SetPresenter(NpcCharacterAnimation value)
        {
            if (value == null || value == presenter)
                return;

            if (employeeIdentifier != null)
            {
                employeeIdentifier.SetActive(false);
                Destroy(employeeIdentifier);
            }

            presenter = value;
            if (placeholderRenderer != null)
                placeholderRenderer.enabled = false;
            AttachEmployeeIdentifier();
            SynchronizePresenter();
        }

        private void OnEnable()
        {
            if (presenter == null)
                presenter = GetComponentInChildren<NpcCharacterAnimation>();
            SynchronizePresenter();
        }

        private void SynchronizePresenter()
        {
            presenter?.SetPaused(paused);
            ApplyAngerPresentation();
            ShowCurrentState();
        }

        private void Update()
        {
            if (paused) return;

            if (activeEvent is EventPlayback playback)
            {
                float previousProgress = playback.Progress;
                playback.Advance(Time.deltaTime);
                if (playback.State == NpcAnimationState.WalkFall && previousProgress < NpcMistakeMotion.WalkFallImpactProgress)
                    AdvanceWalkingFall(playback.Progress);
                if (playback.IsComplete)
                {
                    ClearEvent();
                    if (playback.State == NpcAnimationState.Clean) DiningBinCleaningFinished?.Invoke();
                }
                else
                {
                    activeEvent = playback;
                    ShowCurrentState();
                }
                if (playback.State == NpcAnimationState.WalkFall &&
                    previousProgress < NpcMistakeMotion.WalkFallImpactProgress &&
                    playback.Progress >= NpcMistakeMotion.WalkFallImpactProgress)
                    WalkingFallImpacted?.Invoke(walkingFallStress);
                return;
            }

            if (previewTrashWalk) WalkToTrashBin();
            AdvanceAction();
            ShowCurrentState();
        }

        private void WalkToTrashBin()
        {
            transform.position = Vector3.MoveTowards(transform.position, trashPreviewDestination, 1.25f * Time.deltaTime);
            if (transform.position == trashPreviewDestination)
                Play(NpcAnimationState.DiscardTrash);
        }

        private void AdvanceAction()
        {
            cycleElapsed += Time.deltaTime;
            float duration = ActionDuration;
            if (cycleElapsed < duration) return;

            switch (CurrentState)
            {
                case NpcAnimationState.SitDown:
                    Play(NpcAnimationState.Seated);
                    break;
                case NpcAnimationState.Checkout:
                    Play(NpcAnimationState.Idle);
                    CheckoutAnimationFinished?.Invoke();
                    break;
                case NpcAnimationState.DiscardTrash:
                case NpcAnimationState.Stock when stockOnce:
                case NpcAnimationState.Point when pointOnceTarget != null:
                    Play(NpcAnimationState.Idle);
                    break;
                default:
                    cycleElapsed = Mathf.Repeat(cycleElapsed, duration);
                    break;
            }
        }

        private void LateUpdate()
        {
            if (activeEvent is EventPlayback playback && playback.State == NpcAnimationState.StockSlip)
            {
                UpdateStockSlipProp(playback.Progress);
                return;
            }
            if (IsCleaningDiningBin)
            {
                UpdateBroom(presenter != null ? presenter.RightHand : null);
                return;
            }
            if (IsPlayingEvent) return;
            Transform hand = presenter != null ? presenter.RightHand : null;
            UpdateTrashPreview(hand);
            bool stocking = CurrentState == NpcAnimationState.Stock && hand != null;
            GameObject stockProp = placementProp != null ? placementProp.gameObject : stockPreview;
            if (stockProp != null)
            {
                if (stockProp.activeSelf != stocking)
                    stockProp.SetActive(stocking);
                if (stocking)
                {
                    float phase = cycleElapsed / Mathf.Max(0.1f, workCycleSeconds);
                    if (phase >= 0.65f && stockPlacement is NpcStockPlacement shelf)
                    {
                        Quaternion rotation = shelf.Product != null ? shelf.Product.transform.rotation : shelf.Facing;
                        Vector3 pivot = rotation * Vector3.Scale(placementProp.localBounds.center, stockProp.transform.lossyScale);
                        stockProp.transform.SetPositionAndRotation(shelf.ShelfContact - pivot, rotation);
                    }
                    else if (phase >= 0.65f && stockTarget != null)
                        stockProp.transform.SetPositionAndRotation(stockTarget.position, stockTarget.rotation);
                    else
                        FollowGrip(stockProp.transform, placementProp != null ? placementProp : stockPropRenderer);
                }
            }

            UpdateBroom(CurrentState == NpcAnimationState.Clean ? hand : null);
        }

        private void UpdateBroom(Transform hand)
        {
            bool cleaning = hand != null;
            if (cleaning && broomPreview == null && !triedRuntimeBroomLoad)
            {
                EnsureRuntimeBroomPreview();
            }

            if (broomPreview != null)
            {
                if (broomPreview.activeSelf != cleaning)
                    broomPreview.SetActive(cleaning);
                if (cleaning)
                {
                    Vector3 floor = hand.position + transform.forward * 0.32f;
                    floor.y = transform.position.y + (ownsRuntimeBroomPreview ? 0.01f : 0.08f);
                    Vector3 shaft = hand.position - floor;
                    if (shaft.sqrMagnitude > 0.001f)
                        broomPreview.transform.SetPositionAndRotation(floor,
                            Quaternion.FromToRotation(Vector3.up, shaft.normalized));
                }
            }
        }

        private void EnsureRuntimeBroomPreview()
        {
            triedRuntimeBroomLoad = true;
            GameObject prefab = Resources.Load<GameObject>("Tools/Broom/Broom_001")
                                ?? Resources.Load<GameObject>("Tools/Broom/Broom_002");
            if (prefab == null) return;

            GameObject wrapper = new GameObject("RuntimeEmployeeBroom");
            wrapper.transform.SetParent(transform, false);

            GameObject visual = Instantiate(prefab, wrapper.transform, false);
            visual.name = prefab.name;
            visual.transform.localPosition = Vector3.zero;
            visual.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
            visual.transform.localScale = Vector3.one * 0.78f;

            Collider[] cols = visual.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cols.Length; i++)
            {
                if (cols[i] != null) Destroy(cols[i]);
            }

            wrapper.SetActive(false);
            broomPreview = wrapper;
            ownsRuntimeBroomPreview = true;
        }

        private void UpdateTrashPreview(Transform hand)
        {
            if (trashPreview == null) return;
            bool holding = hand != null && (CurrentState == NpcAnimationState.CarryTrash ||
                (CurrentState == NpcAnimationState.DiscardTrash && cycleElapsed < TrashSeconds * TrashReleasePhase));
            if (trashPreview.activeSelf != holding) trashPreview.SetActive(holding);
            if (holding)
                FollowGrip(trashPreview.transform, trashPropRenderer);
        }

        private void FollowGrip(Transform prop, Renderer propRenderer)
        {
            float halfHeight = propRenderer != null
                ? propRenderer.localBounds.extents.y * Mathf.Abs(prop.lossyScale.y) : 0.035f;
            if (!presenter.TryGetRightHandGrip(halfHeight, out Pose grip)) return;
            Vector3 pivotOffset = propRenderer != null
                ? Vector3.Scale(propRenderer.localBounds.center, prop.lossyScale) : Vector3.zero;
            prop.SetPositionAndRotation(grip.position - grip.rotation * pivotOffset, grip.rotation);
        }

        private void OnDisable()
        {
            activeEvent = null;
            walkingSeconds = 0f;
            previewTrashWalk = false;
            HideWorkProps();
            ClearStockPlacement();
        }

        private void HideWorkProps()
        {
            if (stockPreview != null) stockPreview.SetActive(false);
            if (broomPreview != null) broomPreview.SetActive(false);
            if (trashPreview != null) trashPreview.SetActive(false);
            if (stockSlipFallback != null) stockSlipFallback.SetActive(false);
            if (placementProp != null) placementProp.gameObject.SetActive(false);
            stockSlipRelease = null;
        }

        public bool TryRollStockSlip(Vector3? target = null, NpcStockPlacement? placement = null) =>
            !IsPlayingEvent && RollChance(stockSlipChance) && PlayStockSlip(target, placement);

        public bool PlayStockSlip(Vector3? target = null, NpcStockPlacement? placement = null)
        {
            if (!CanPlay(NpcAnimationState.StockSlip) || presenter.RightHand == null) return false;
            SetStockPlacement(placement);
            target ??= stockPlacement?.ShelfContact;
            if (!target.HasValue && stockTarget != null) target = stockTarget.position;
            return PlayEvent(NpcAnimationState.StockSlip, target, NpcMistakeMotion.StockSlipSeconds);
        }

        private void SetStockPlacement(NpcStockPlacement? placement)
        {
            ClearStockPlacement();
            if (!(placement is NpcStockPlacement shelf) || shelf.Product == null ||
                !shelf.Product.TryGetComponent(out MeshFilter mesh) || mesh.sharedMesh == null) return;

            stockPlacement = shelf;
            transform.rotation = shelf.Facing;
            var prop = new GameObject("Restock product preview");
            prop.SetActive(false);
            prop.transform.localScale = shelf.Product.transform.lossyScale;
            prop.transform.SetParent(transform, true);
            prop.AddComponent<MeshFilter>().sharedMesh = mesh.sharedMesh;
            placementProp = prop.AddComponent<MeshRenderer>();
            placementProp.sharedMaterials = shelf.Product.sharedMaterials;
        }

        private void ClearStockPlacement()
        {
            stockPlacement = null;
            if (placementProp == null) return;
            placementProp.gameObject.SetActive(false);
            Destroy(placementProp.gameObject);
            placementProp = null;
        }

        public bool TryRollWalkingFall(float deltaTime)
        {
            if (paused || IsPlayingEvent || walkingFallChance <= 0f || deltaTime <= 0f) return false;
            walkingSeconds += deltaTime;
            if (walkingSeconds < Mathf.Max(0.25f, walkingFallCheckSeconds)) return false;
            walkingSeconds = 0f;
            return RollChance(walkingFallChance) &&
                PlayEvent(NpcAnimationState.WalkFall, duration: NpcMistakeMotion.WalkFallSeconds);
        }

        public void ResetWalkingFallCheck() => walkingSeconds = 0f;

        private void BeginWalkingFall()
        {
            fallAgent = GetComponent<NavMeshAgent>();
            fallStart = fallAgent != null && fallAgent.isOnNavMesh ? fallAgent.nextPosition : transform.position;
            Vector3 direction = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
            fallEnd = fallStart + direction * NpcMistakeMotion.WalkFallTravel;
            if (fallAgent == null) return;
            if (!fallAgent.isOnNavMesh)
            {
                fallEnd = fallStart;
                return;
            }

            NavMeshQueryFilter filter = NpcNavigation.FilterFor(fallAgent);
            if (NavMesh.Raycast(fallStart, fallEnd, out NavMeshHit edge, filter))
            {
                float room = Vector3.Dot(edge.position - fallStart, direction) - 0.08f;
                fallEnd = fallStart + direction * Mathf.Clamp(room, 0f, NpcMistakeMotion.WalkFallTravel);
            }
            if (NavMesh.SamplePosition(fallEnd, out NavMeshHit landing, 0.12f, filter)) fallEnd = landing.position;
            else fallEnd = fallStart;
        }

        private void AdvanceWalkingFall(float progress)
        {
            Vector3 position = Vector3.Lerp(fallStart, fallEnd, NpcMistakeMotion.SampleWalkFallTravel(progress));
            if (fallAgent == null)
                transform.position = position;
            else if (fallAgent.isOnNavMesh)
                fallAgent.Move(position - fallAgent.nextPosition);
        }

        public void CancelMistakes()
        {
            ResetWalkingFallCheck();
            if (activeEvent?.State is NpcAnimationState.StockSlip or NpcAnimationState.WalkFall)
                ClearEvent();
        }

        private static bool RollChance(float chance) => chance >= 1f || (chance > 0f && UnityEngine.Random.value < chance);

        private void UpdateStockSlipProp(float progress)
        {
            if (presenter == null || presenter.RightHand == null) return;
            GameObject prop = placementProp != null ? placementProp.gameObject :
                stockPreview != null ? stockPreview : GetStockSlipFallback();
            Renderer renderer = placementProp != null ? placementProp : stockPropRenderer;
            if (!prop.activeSelf) prop.SetActive(true);
            if (!stockSlipRelease.HasValue)
            {
                FollowGrip(prop.transform, renderer);
                if (progress < NpcMistakeMotion.StockReleaseProgress) return;
                stockSlipRelease = new Pose(prop.transform.position, prop.transform.rotation);
            }

            float droppedSeconds = (progress - NpcMistakeMotion.StockReleaseProgress) * NpcMistakeMotion.StockSlipSeconds;
            Vector3 pivotOffset = renderer != null ? Vector3.Scale(renderer.localBounds.center, prop.transform.lossyScale) : Vector3.zero;
            Pose release = stockSlipRelease.Value;
            release.position += release.rotation * pivotOffset;
            float floorClearance = renderer != null ? Mathf.Clamp(renderer.bounds.extents.magnitude * 0.75f, 0.028f, 0.16f) : 0.075f;
            Pose drop = NpcMistakeMotion.SampleDroppedProduct(release,
                -transform.forward + transform.right * 0.30f, droppedSeconds, transform.position.y + floorClearance);
            drop.position -= drop.rotation * pivotOffset;
            prop.transform.SetPositionAndRotation(drop.position, drop.rotation);
        }

        private GameObject GetStockSlipFallback()
        {
            if (stockSlipFallback != null) return stockSlipFallback;
            stockSlipFallback = GameObject.CreatePrimitive(PrimitiveType.Cube);
            stockSlipFallback.name = "Stock slip product";
            stockSlipFallback.transform.SetParent(transform, false);
            stockSlipFallback.transform.localScale = new Vector3(0.11f, 0.14f, 0.075f);
            stockSlipFallback.GetComponent<Collider>().enabled = false;
            var color = new MaterialPropertyBlock();
            color.SetColor("_BaseColor", new Color(0.88f, 0.46f, 0.18f));
            stockSlipFallback.GetComponent<Renderer>().SetPropertyBlock(color);
            return stockSlipFallback;
        }

        public bool PlayEvent(NpcAnimationState state, Vector3? target = null, float duration = 2f)
        {
            if (!isActiveAndEnabled || presenter == null || !presenter.CanShow(state) ||
                duration <= 0f || float.IsNaN(duration) || float.IsInfinity(duration))
                return false;

            activeEvent = new EventPlayback(state, target, duration);
            if (state == NpcAnimationState.WalkFall) BeginWalkingFall();
            HideWorkProps();
            ApplyAngerPresentation();
            presenter.Replay(state, target);
            return true;
        }

        public void ClearEvent()
        {
            if (!IsPlayingEvent) return;

            if (activeEvent?.State == NpcAnimationState.StockSlip)
            {
                HideWorkProps();
                ClearStockPlacement();
            }
            if (IsCleaningDiningBin) UpdateBroom(null);
            activeEvent = null;
            ApplyAngerPresentation();
            ShowCurrentState();
        }

        public bool SitAt(Transform anchor)
        {
            if (anchor == null || !CanPlay(NpcAnimationState.SitDown) || !CanPlay(NpcAnimationState.Seated))
                return false;
            var agent = GetComponent<NavMeshAgent>();
            if (agent != null && agent.isActiveAndEnabled)
            {
                if (!agent.isOnNavMesh || agent.pathPending ||
                    (agent.hasPath && agent.remainingDistance > agent.stoppingDistance + 0.05f) ||
                    !agent.Warp(anchor.position))
                    return false;
            }
            else
            {
                transform.position = anchor.position;
            }
            transform.rotation = anchor.rotation;
            return Play(NpcAnimationState.SitDown);
        }

        public bool SitAtConfiguredSeat() => SitAt(seatAnchor);

        // The demo scenes have an unobstructed path and no navigation agent on the employee.
        public bool PreviewTrashDisposal()
        {
            if (trashTarget == null || GetComponent<NavMeshAgent>() != null ||
                !CanPlay(NpcAnimationState.CarryTrash))
                return false;

            Vector3 delta = Vector3.ProjectOnPlane(trashTarget.position - transform.position, Vector3.up);
            if (delta.sqrMagnitude > 0.0001f)
                transform.rotation = Quaternion.LookRotation(delta);
            trashPreviewDestination = transform.position + delta.normalized * Mathf.Max(0f, delta.magnitude - 0.38f);
            Play(NpcAnimationState.CarryTrash);
            previewTrashWalk = true;
            return true;
        }

        public bool PlayStockOnce() => PlayStockOnce(null);

        public bool PlayStockOnce(NpcStockPlacement? placement)
        {
            if (!CanPlay(NpcAnimationState.Stock)) return false;
            SetStockPlacement(placement);
            cycleElapsed = 0f;
            stockOnce = true;
            return Play(NpcAnimationState.Stock);
        }

        public bool PlayPointOnce(Transform target)
        {
            if (target == null || CurrentState != NpcAnimationState.Idle || !CanPlay(NpcAnimationState.Point))
                return false;
            Vector3 direction = Vector3.ProjectOnPlane(target.position - transform.position, Vector3.up);
            if (direction.sqrMagnitude > 0.01f)
                transform.rotation = Quaternion.LookRotation(direction);
            pointOnceTarget = target;
            return Play(NpcAnimationState.Point);
        }

        public bool Play(NpcAnimationState state)
        {
            if (IsPlayingEvent) return false;

            switch (state)
            {
                case NpcAnimationState.Idle:
                case NpcAnimationState.Walk:
                case NpcAnimationState.Stock:
                case NpcAnimationState.Clean:
                case NpcAnimationState.Rest:
                case NpcAnimationState.Point:
                case NpcAnimationState.Anger:
                case NpcAnimationState.SitDown:
                case NpcAnimationState.Seated:
                case NpcAnimationState.CarryTrash:
                    break;
                case NpcAnimationState.Checkout:
                    if (registerTarget == null) return false;
                    break;
                case NpcAnimationState.DiscardTrash:
                    if (trashTarget == null) return false;
                    break;
                default:
                    return false;
            }

            if (CurrentState != state)
            {
                if (CurrentState == NpcAnimationState.Stock && state != NpcAnimationState.Stock)
                    ClearStockPlacement();
                CurrentState = state;
                cycleElapsed = 0f;
                previewTrashWalk = false;
                if (state != NpcAnimationState.Stock) stockOnce = false;
                if (state != NpcAnimationState.Point) pointOnceTarget = null;
            }

            ShowCurrentState();
            return true;
        }

        public bool CanPlay(NpcAnimationState state) =>
            isActiveAndEnabled && !IsPlayingEvent && presenter != null && presenter.CanShow(state);

        public void SetAngerGesture(AngerGesture gesture, float progress, Vector3 target)
        {
            lastAnger = (gesture, progress, target);
            ApplyAngerPresentation();
        }

        private void ApplyAngerPresentation()
        {
            if (presenter == null) return;
            if (IsPlayingEvent)
                presenter.SetAngerGesture(AngerGesture.Shout, 0f, Vector3.zero);
            else
                presenter.SetAngerGesture(lastAnger.Gesture, lastAnger.Progress, lastAnger.Target);
        }

        public void SetPaused(bool value)
        {
            paused = value;
            presenter?.SetPaused(value);
        }

        private void ShowCurrentState()
        {
            if (presenter == null)
                return;

            if (activeEvent is EventPlayback playback)
            {
                presenter.Show(playback.State, playback.Target, playback.Progress);
                return;
            }

            Transform target = CurrentState switch
            {
                NpcAnimationState.Stock => stockTarget,
                NpcAnimationState.Point => pointOnceTarget != null ? pointOnceTarget : pointTarget,
                NpcAnimationState.Checkout => registerTarget,
                NpcAnimationState.DiscardTrash => trashTarget,
                _ => null
            };
            Vector3? aim = CurrentState == NpcAnimationState.Stock && stockPlacement.HasValue
                ? stockPlacement.Value.ShelfContact : target != null ? (Vector3?)target.position : null;
            if (aim.HasValue && CurrentState == NpcAnimationState.Point && pointOnceTarget != null)
                aim += Vector3.up;
            presenter.Show(CurrentState, aim, cycleElapsed / ActionDuration);
        }

        private float ActionDuration => CurrentState switch
        {
            NpcAnimationState.Checkout => CheckoutSeconds,
            NpcAnimationState.SitDown => NpcCharacterAnimation.SitDownSeconds,
            NpcAnimationState.DiscardTrash => TrashSeconds,
            NpcAnimationState.Point when pointOnceTarget != null => 0.9f,
            _ => Mathf.Max(0.1f, workCycleSeconds)
        };
    }
}
