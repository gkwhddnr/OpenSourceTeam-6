using System;
using System.Collections.Generic;
using OpenSourceTeam6.Customers.Unity;
using UnityEngine;

namespace OpenSourceTeam6.Customers.Demo
{
    [DisallowMultipleComponent]
    public sealed class EmployeeScenarioPreview : MonoBehaviour
    {
        private enum Station { Clear, Handoff, Shelf, Ground, Bowl, Plate, Drink, Table, Drain, Phone, Celebration }
        private enum CustomerAction { Purchase, WalkToSeat, Sit, Eat, Stand, CollectPackaging, WalkToBin, Discard, Exit }
        private enum EventScene { None, Escort, Fire }

        private static readonly (CustomerAction Action, float Seconds)[] Takeaway =
        {
            (CustomerAction.Purchase, 1.4f), (CustomerAction.Exit, 3.6f)
        };
        private static readonly (CustomerAction Action, float Seconds)[] LeaveAtTable =
        {
            (CustomerAction.Purchase, 1.4f), (CustomerAction.WalkToSeat, 1.4f),
            (CustomerAction.Sit, NpcCharacterAnimation.SitDownSeconds), (CustomerAction.Eat, 3.2f),
            (CustomerAction.Stand, 0.9f), (CustomerAction.Exit, 2.2f)
        };
        private static readonly (CustomerAction Action, float Seconds)[] DisposeAtBin =
        {
            (CustomerAction.Purchase, 1.4f), (CustomerAction.WalkToSeat, 1.4f),
            (CustomerAction.Sit, NpcCharacterAnimation.SitDownSeconds), (CustomerAction.Eat, 3.2f),
            (CustomerAction.Stand, 0.9f), (CustomerAction.CollectPackaging, 1.15f), (CustomerAction.WalkToBin, 1.35f),
            (CustomerAction.Discard, 1.3f), (CustomerAction.Exit, 1.7f)
        };

        private readonly struct Beat
        {
            public readonly int Chapter;
            public readonly string Label;
            public readonly NpcAnimationState State;
            public readonly Station Station;
            public readonly float Seconds;
            public readonly float Travel;
            public readonly (CustomerAction Action, float Seconds)[] CustomerSteps;
            public readonly EventScene Event;

            public Beat(int chapter, string label, NpcAnimationState state, Station station, float seconds, float travel = 0f)
            {
                Chapter = chapter;
                Label = label;
                State = state;
                Station = station;
                Seconds = seconds;
                Travel = travel;
                CustomerSteps = null;
                Event = EventScene.None;
            }

            public Beat(string label, (CustomerAction Action, float Seconds)[] steps)
            {
                Chapter = 7;
                Label = label;
                State = NpcAnimationState.Handoff;
                Station = steps == Takeaway ? Station.Handoff : Station.Bowl;
                Travel = 0f;
                CustomerSteps = steps;
                Event = EventScene.None;
                Seconds = 0f;
                foreach (var step in steps) Seconds += step.Seconds;
            }

            public Beat(int chapter, string label, EventScene eventScene, float seconds)
                : this(chapter, label, NpcAnimationState.Walk, Station.Clear, seconds)
            {
                Event = eventScene;
            }
        }

        private readonly struct PropPose
        {
            private readonly Transform target;
            private readonly Pose home;

            public PropPose(Transform target)
            {
                this.target = target;
                home = target != null ? new Pose(target.position, target.rotation) : default;
            }

            public void Restore() => Set(home);

            public void Follow(NpcCharacterAnimation character, float halfHeight = 0.045f)
            {
                if (target != null && character != null && character.TryGetRightHandGrip(halfHeight, out Pose grip))
                    Set(grip);
            }

            public bool TryRead(out Pose pose)
            {
                pose = target != null ? new Pose(target.position, target.rotation) : default;
                return target != null;
            }

            public void Set(Pose pose)
            {
                if (target != null)
                    target.SetPositionAndRotation(pose.position, pose.rotation);
            }
        }

        private sealed class ConfettiPreview
        {
            private readonly struct Tile
            {
                public readonly Transform Transform;
                public readonly Pose Home;
                public readonly bool InitiallyActive;

                public Tile(Transform tile)
                {
                    Transform = tile;
                    Home = new Pose(tile.localPosition, tile.localRotation);
                    InitiallyActive = tile.gameObject.activeSelf;
                }

                public void SetVisible(bool visible)
                {
                    if (Transform.gameObject.activeSelf != visible)
                        Transform.gameObject.SetActive(visible);
                }
            }

            private readonly GameObject station;
            private readonly Tile[] tiles;

            public ConfettiPreview(GameObject station)
            {
                this.station = station;
                var cached = new List<Tile>();
                foreach (Transform child in station.transform)
                    if (child.name.StartsWith("Confetti ", StringComparison.Ordinal))
                        cached.Add(new Tile(child));
                tiles = cached.ToArray();
            }

            public void Resume(float seconds, float duration)
            {
                if (station == null)
                    return;
                station.SetActive(true);
                Sample(seconds, duration);
            }

            public void Hide()
            {
                if (station != null)
                    station.SetActive(false);
                Reset();
            }

            public void Reset()
            {
                foreach (Tile tile in tiles)
                {
                    if (tile.Transform == null)
                        continue;
                    tile.Transform.SetLocalPositionAndRotation(tile.Home.position, tile.Home.rotation);
                    tile.SetVisible(tile.InitiallyActive);
                }
            }

            public void Sample(float seconds, float duration)
            {
                // The playback clock also controls confetti pause and replay.
                for (int i = 0; i < tiles.Length; i++)
                {
                    Tile tile = tiles[i];
                    if (tile.Transform == null)
                        continue;

                    Vector3 home = tile.Home.position;
                    float age = seconds - 0.08f - (i % 9) * 0.11f;
                    float height = 2.25f + home.y * 0.23f + age * 0.2f - age * age * 0.58f;
                    bool visible = tile.InitiallyActive && age >= 0f && height >= 0.025f && seconds < duration;
                    tile.SetVisible(visible);
                    if (!visible)
                        continue;

                    float spread = 0.72f + age * 0.28f;
                    float flutter = age * 8f + i * 1.71f;
                    var position = new Vector3(
                        home.x * spread + Mathf.Sin(flutter) * 0.13f,
                        height,
                        0.38f + (home.z - 0.38f) * spread + Mathf.Cos(flutter * 0.65f) * 0.1f);
                    Quaternion tumble = Quaternion.Euler(age * (160f + (i % 4) * 37f),
                        age * (i % 2 == 0 ? 117f : -117f), Mathf.Sin(flutter) * 34f);
                    tile.Transform.SetLocalPositionAndRotation(position, tile.Home.rotation * tumble);
                }
            }
        }

        private sealed class CustomerPreview
        {
            private const float HandoffProgress = 0.57f;
            private const float DiscardProgress = 0.68f;
            private readonly EmployeeScenarioPreview preview;
            private readonly GameObject station;
            private readonly GameObject chair;
            private readonly GameObject bin;
            private readonly GameObject purchase;
            private readonly Transform bowl;
            private readonly GameObject food;
            private readonly PropPose bowlPose;
            private readonly Pose cashierHome;
            private readonly Renderer[] customerRenderers;
            private readonly Vector3 checkoutPosition;
            private readonly Vector3 checkoutContact;
            private readonly Vector3 tableContact;
            private readonly Vector3 binPosition;
            private readonly Vector3 binOpening;
            private readonly Vector3 exitPosition;
            private readonly int sitDownHash;
            private (CustomerAction Action, float Seconds)[] steps;
            private CustomerAction action;
            private float progress;
            private bool hasStandUp;
            private bool completed;
            private Pose? discardPose;

            public CustomerPreview(EmployeeScenarioPreview preview)
            {
                this.preview = preview;
                Transform table = preview.GetStation(Station.Bowl).transform;
                bowl = table.Find("Bowl");
                food = table.Find("Food")?.gameObject;
                bowlPose = new PropPose(bowl);
                purchase = preview.handoffProp?.gameObject;
                if (preview.receiver != null)
                    cashierHome = new Pose(preview.receiver.transform.position, preview.receiver.transform.rotation);
                customerRenderers = Array.FindAll(preview.actor.GetComponentsInChildren<Renderer>(true),
                    renderer => !renderer.forceRenderingOff);
                sitDownHash = Animator.StringToHash(preview.animator.GetLayerName(0) + ".SitDown");

                station = new GameObject("Customer preview props");
                station.transform.SetParent(preview.transform, false);
                station.transform.position = preview.actorHome.position;
                var trim = table.Find("Table top")?.GetComponent<Renderer>()?.sharedMaterial;
                var accent = bowl != null ? bowl.GetComponent<Renderer>()?.sharedMaterial : trim;
                checkoutPosition = Point(-1.24f, 0f, 0.16f);
                checkoutContact = Point(-1.26f, 1.05f, -0.42f);
                tableContact = bowl != null ? bowl.position : Point(0.14f, 0.86f, -0.48f);
                binPosition = Point(1.55f, 0f, 0.08f);
                binOpening = Point(1.52f, 0.76f, -0.47f);
                exitPosition = Point(3.35f, 0f, 0.61f);

                var checkout = new GameObject("Checkout counter");
                checkout.transform.SetParent(station.transform, false);
                Shape(checkout.transform, "Counter", new Vector3(-1.25f, 0.45f, -0.47f),
                    new Vector3(0.68f, 0.90f, 0.33f), trim);
                Shape(checkout.transform, "POS", new Vector3(-1.50f, 0.96f, -0.52f),
                    new Vector3(0.14f, 0.12f, 0.14f), accent);

                chair = new GameObject("Dining stool");
                chair.transform.SetParent(station.transform, false);
                Shape(chair.transform, "Seat", new Vector3(0f, 0.43f, 0.17f), new Vector3(0.39f, 0.06f, 0.33f), accent);
                Shape(chair.transform, "Base", new Vector3(0f, 0.20f, 0.17f), new Vector3(0.17f, 0.40f, 0.17f), trim);

                bin = new GameObject("Packaging bin");
                bin.transform.SetParent(station.transform, false);
                Shape(bin.transform, "Base", new Vector3(1.52f, 0.05f, -0.47f), new Vector3(0.36f, 0.10f, 0.36f), trim);
                for (int side = -1; side <= 1; side += 2)
                {
                    Shape(bin.transform, "Side", new Vector3(1.52f + side * 0.17f, 0.39f, -0.47f),
                        new Vector3(0.03f, 0.68f, 0.36f), trim);
                    Shape(bin.transform, "Side", new Vector3(1.52f, 0.39f, -0.47f + side * 0.17f),
                        new Vector3(0.32f, 0.68f, 0.03f), trim);
                }
                Shape(bin.transform, "Bin label", new Vector3(1.52f, 0.55f, -0.655f),
                    new Vector3(0.16f, 0.07f, 0.012f), accent);
            }

            public NpcAnimationState State => action == CustomerAction.WalkToSeat || action == CustomerAction.Exit && steps == Takeaway
                ? NpcAnimationState.Walk : MotionFor(steps, action, hasStandUp);

            public static NpcAnimationState MotionFor((CustomerAction Action, float Seconds)[] route, CustomerAction action,
                bool hasStandUp) => action switch
            {
                CustomerAction.Purchase => NpcAnimationState.Handoff,
                CustomerAction.Stand when hasStandUp => NpcAnimationState.DiningStandUp,
                CustomerAction.Sit or CustomerAction.Stand => NpcAnimationState.SitDown,
                CustomerAction.Eat => NpcAnimationState.EatBowl,
                CustomerAction.CollectPackaging => NpcAnimationState.Pickup,
                CustomerAction.WalkToBin or CustomerAction.WalkToSeat => NpcAnimationState.CarryTrash,
                CustomerAction.Exit when route == Takeaway => NpcAnimationState.CarryTrash,
                CustomerAction.Discard => NpcAnimationState.DiscardTrash,
                _ => NpcAnimationState.Walk
            };

            public string StepLabel => completed ? "Customer has left" : action switch
            {
                CustomerAction.Purchase => "Collecting purchase",
                CustomerAction.WalkToSeat => "Walking to the table",
                CustomerAction.Sit => "Sitting down",
                CustomerAction.Eat => "Eating",
                CustomerAction.Stand => "Standing up",
                CustomerAction.CollectPackaging => "Picking up empty packaging",
                CustomerAction.WalkToBin => "Carrying empty packaging",
                CustomerAction.Discard => "Putting packaging in the bin",
                _ => "Walking out"
            };

            public void Begin((CustomerAction Action, float Seconds)[] route, bool hasStandUp)
            {
                steps = route;
                this.hasStandUp = hasStandUp;
                completed = false;
                discardPose = null;
                station.SetActive(true);
                chair.SetActive(route != Takeaway);
                bin.SetActive(route == DisposeAtBin);
                preview.GetStation(Station.Handoff).SetActive(true);
                if (purchase != null) purchase.SetActive(route == Takeaway);
                if (food != null) food.SetActive(false);
                if (preview.receiver != null)
                {
                    Vector3 cashierPosition = Point(-1.45f, 0f, -1.04f);
                    preview.receiver.transform.SetPositionAndRotation(cashierPosition,
                        FaceWithRightShoulder(cashierPosition, checkoutContact, cashierHome.rotation));
                    preview.receiver.gameObject.SetActive(true);
                }
            }

            public void Reset()
            {
                station.SetActive(false);
                if (purchase != null) purchase.SetActive(true);
                if (food != null) food.SetActive(true);
                if (bowl != null) bowl.gameObject.SetActive(true);
                bowlPose.Restore();
                SetCustomerVisible(true);
                if (preview.receiver != null)
                    preview.receiver.transform.SetPositionAndRotation(cashierHome.position, cashierHome.rotation);
            }

            public void Sample(float time, float totalSeconds)
            {
                completed = time >= totalSeconds;
                for (int i = 0; i < steps.Length; i++)
                {
                    var step = steps[i];
                    if (time < step.Seconds || i == steps.Length - 1)
                    {
                        action = step.Action;
                        progress = Mathf.Clamp01(time / step.Seconds);
                        break;
                    }
                    time -= step.Seconds;
                }

                Pose home = preview.actorHome;
                Vector3 position = action switch
                {
                    CustomerAction.Purchase => checkoutPosition,
                    CustomerAction.WalkToSeat => Vector3.Lerp(checkoutPosition, home.position, progress),
                    CustomerAction.WalkToBin => Vector3.Lerp(home.position, binPosition, progress),
                    CustomerAction.Discard => binPosition,
                    CustomerAction.Exit => Vector3.Lerp(ExitStart, exitPosition, progress),
                    _ => home.position
                };
                Quaternion facing = action switch
                {
                    CustomerAction.Purchase => FaceWithRightShoulder(position, checkoutContact, home.rotation),
                    CustomerAction.WalkToSeat => Approach(checkoutPosition, home.position, home.rotation),
                    CustomerAction.CollectPackaging => FaceWithRightShoulder(position, tableContact, home.rotation),
                    CustomerAction.WalkToBin => Approach(home.position, binPosition, FaceWithRightShoulder(binPosition, binOpening, home.rotation)),
                    CustomerAction.Discard => FaceWithRightShoulder(position, binOpening, home.rotation),
                    CustomerAction.Exit => Quaternion.LookRotation(exitPosition - ExitStart),
                    _ => home.rotation
                };
                preview.actor.SetPositionAndRotation(position, facing);
                Vector3? contact = action switch
                {
                    CustomerAction.Purchase => checkoutContact,
                    CustomerAction.CollectPackaging => tableContact,
                    CustomerAction.Discard => binOpening,
                    _ => null
                };
                preview.employee.Show(MotionFor(steps, action, hasStandUp), contact, progress);
                if (action == CustomerAction.Sit || action == CustomerAction.Stand && !hasStandUp)
                    preview.animator.Play(sitDownHash, 0, Mathf.Min(action == CustomerAction.Sit ? progress : 1f - progress, 0.999f));
                if (preview.receiver != null)
                    preview.receiver.Show(action == CustomerAction.Purchase ? NpcAnimationState.Handoff : NpcAnimationState.Idle,
                        checkoutContact, progress);
                SetCustomerVisible(!completed);
            }

            public void UpdateProps()
            {
                NpcCharacterAnimation holdingPurchase = action == CustomerAction.Purchase && progress < HandoffProgress &&
                    preview.receiver != null ? preview.receiver : preview.employee;
                if (purchase != null)
                {
                    bool showPurchase = steps == Takeaway && !completed;
                    purchase.SetActive(showPurchase);
                    if (showPurchase) preview.handoffPose.Follow(holdingPurchase, 0.06f);
                }
                if (steps == Takeaway || bowl == null) return;

                bool seatedWithFood = action == CustomerAction.Eat || action == CustomerAction.Sit && progress >= 0.55f;
                if (food != null) food.SetActive(seatedWithFood);
                if (action is CustomerAction.Purchase or CustomerAction.WalkToSeat || action == CustomerAction.Sit && !seatedWithFood)
                    bowlPose.Follow(holdingPurchase, 0.06f);
                else if (action == CustomerAction.CollectPackaging && progress >= 0.52f || action == CustomerAction.WalkToBin ||
                    action == CustomerAction.Discard && progress < DiscardProgress)
                {
                    bowlPose.Follow(preview.employee, 0.06f);
                    if (bowlPose.TryRead(out Pose held)) discardPose = held;
                }
                else if (steps == DisposeAtBin && action >= CustomerAction.Discard)
                {
                    float drop = action == CustomerAction.Exit ? 1f : Mathf.InverseLerp(DiscardProgress, 0.91f, progress);
                    Pose release = discardPose ?? new Pose(binOpening, Quaternion.identity);
                    Vector3 bottom = binOpening - Vector3.up * 0.58f;
                    bowlPose.Set(new Pose(Vector3.Lerp(release.position, bottom, drop * drop), release.rotation));
                }
                else
                    bowlPose.Restore();
            }

            private Vector3 ExitStart => steps == Takeaway ? checkoutPosition : steps == DisposeAtBin ? binPosition : preview.actorHome.position;

            private Vector3 Point(float x, float y, float z) => preview.actorHome.position + new Vector3(x, y, z);

            private Quaternion Approach(Vector3 from, Vector3 to, Quaternion finalFacing)
            {
                float turn = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.78f, 1f, progress));
                return Quaternion.Slerp(Quaternion.LookRotation(to - from), finalFacing, turn);
            }

            private void SetCustomerVisible(bool visible)
            {
                foreach (var renderer in customerRenderers) renderer.forceRenderingOff = !visible;
            }

            private static void Shape(Transform parent, string name, Vector3 position, Vector3 size, Material material)
            {
                var part = GameObject.CreatePrimitive(PrimitiveType.Cube);
                part.name = name;
                part.transform.SetParent(parent, false);
                part.transform.localPosition = position;
                part.transform.localScale = size;
                if (material != null) part.GetComponent<Renderer>().sharedMaterial = material;
                Collider collider = part.GetComponent<Collider>();
                collider.enabled = false;
                Destroy(collider);
            }
        }

        private static readonly string[] Chapters = { "Day 3", "Day 4", "Day 5", "Day 6", "Day 7", "Ending", "Mistakes", "Customers" };
        private static readonly Beat[] Beats =
        {
            new(0, "Hand over an item", NpcAnimationState.Handoff, Station.Handoff, 2.4f),
            new(1, "Sweep the shelf", NpcAnimationState.ShelfSweep, Station.Shelf, 2.8f),
            new(1, "Pick up a dropped item", NpcAnimationState.GroundPickup, Station.Ground, 2.1f),
            new(1, "Eat from a bowl", NpcAnimationState.EatBowl, Station.Bowl, 3f),
            new(1, "Eat from a plate", NpcAnimationState.EatPlate, Station.Plate, 3f),
            new(1, "Drink", NpcAnimationState.Drink, Station.Drink, 2.5f),
            new(1, "Wipe the table", NpcAnimationState.CleanTable, Station.Table, 3f),
            new(2, "Check the floor drain", NpcAnimationState.CrouchInteract, Station.Drain, 2.8f),
            new(3, "Crouch walk", NpcAnimationState.Sneak, Station.Clear, 3.2f, 2f),
            new(3, "Run to the side", NpcAnimationState.NinjaSprint, Station.Clear, 1.5f, 3.3f),
            new(3, "Look around", NpcAnimationState.Suspicious, Station.Clear, 2.7f),
            new(3, "Raise hands", NpcAnimationState.Surrender, Station.Clear, 2.8f),
            new(3, "Call for assistance", NpcAnimationState.PhoneCall, Station.Phone, 3f),
            new(3, "Signal to stop", NpcAnimationState.StopGesture, Station.Clear, 2.5f),
            new(3, "Police escort after 112 report", EventScene.Escort, EmployeeEventPreview.EscortSeconds),
            new(4, "Text while walking", NpcAnimationState.WalkTexting, Station.Phone, 3.8f, 2.4f),
            new(4, "Text while standing", NpcAnimationState.IdleTexting, Station.Phone, 3f),
            new(4, "Give a thumbs-up", NpcAnimationState.ThumbsUp, Station.Clear, 2.3f),
            new(5, "Celebrate", NpcAnimationState.Celebrate, Station.Celebration, 3f),
            new(5, "Confetti celebration", NpcAnimationState.Confetti, Station.Celebration, 3.2f),
            new(5, "Stand alone", NpcAnimationState.Lonely, Station.Clear, 3f),
            new(5, "Stumble while running", NpcAnimationState.FallReaction, Station.Clear, 2.2f, 2.2f),
            new(5, "Give a warning gesture", NpcAnimationState.Warn, Station.Clear, 2.7f),
            new(5, "Employee fire ending", EventScene.Fire, EmployeeEventPreview.FireSeconds),
            new(6, "Drop an item while stocking", NpcAnimationState.StockSlip, Station.Shelf, NpcMistakeMotion.StockSlipSeconds),
            new(6, "Trip and get back up", NpcAnimationState.WalkFall, Station.Clear, NpcMistakeMotion.WalkFallSeconds, NpcMistakeMotion.WalkFallTravel),
            new("Pick up purchase and leave", Takeaway),
            new("Dine and leave the wrapper", LeaveAtTable),
            new("Dine and use the bin", DisposeAtBin)
        };

        [SerializeField] private NpcCharacterAnimation employee;
        [SerializeField] private NpcCharacterAnimation receiver;
        [SerializeField] private GameObject[] stationObjects;
        [SerializeField] private Transform[] contactPoints;
        [SerializeField] private Transform handoffProp;
        [SerializeField] private Transform droppedProp;
        [SerializeField] private Transform drinkProp;
        [SerializeField] private Transform phoneProp;
        [SerializeField] private NpcCharacterRoster eventRoster;

        private Transform actor;
        private Animator animator;
        private Pose actorHome;
        private PropPose handoffPose;
        private PropPose droppedPose;
        private PropPose drinkPose;
        private PropPose phonePose;
        private PropPose stockSlipPose;
        private Pose? stockSlipRelease;
        private Transform stockSlipContact;
        private int selection;
        private int chapter;
        private float elapsed;
        private bool playing;
        private bool playAll;
        private bool hasSelection;
        private ConfettiPreview confetti;
        private CustomerPreview customerPreview;
        private EmployeeEventPreview eventPreview;
        private GUIStyle titleStyle;
        private Vector2 scroll;

        private Beat CurrentBeat => Beats[selection];

        public int ClipCount => Beats.Length;
        public NpcAnimationState ActiveState => CurrentBeat.Event != EventScene.None ? eventPreview.State :
            CurrentBeat.CustomerSteps == null ? CurrentBeat.State : customerPreview.State;
        public float NormalizedProgress => Mathf.Clamp01(elapsed / CurrentBeat.Seconds);
        public bool IsPlaying => playing;

        private void Awake()
        {
            if (employee == null)
            {
                enabled = false;
                return;
            }

            actor = employee.transform;
            animator = employee.GetComponent<Animator>();
            actorHome = new Pose(actor.position, actor.rotation);
            handoffPose = new PropPose(handoffProp);
            droppedPose = new PropPose(droppedProp);
            drinkPose = new PropPose(drinkProp);
            phonePose = new PropPose(phoneProp);
            int shelf = (int)Station.Shelf;
            if (stationObjects != null && shelf < stationObjects.Length && stationObjects[shelf] != null)
            {
                stockSlipPose = new PropPose(stationObjects[shelf].transform.Find("Shelf product"));
                stockSlipContact = stationObjects[shelf].transform.Find("Stock contact");
            }
            int celebration = (int)Station.Celebration;
            if (stationObjects != null && celebration < stationObjects.Length && stationObjects[celebration] != null)
                confetti = new ConfettiPreview(stationObjects[celebration]);
        }

        private void Start() => SelectClip(0);

        public bool SelectClip(int index)
        {
            if ((uint)index >= (uint)Beats.Length || employee == null)
                return false;

            Beat beat = Beats[index];
            if (!CanSelectBeat(beat, out bool hasStandUp)) return false;

            if (hasSelection)
            {
                if (CurrentBeat.Event != EventScene.None)
                    eventPreview.Hide();
                if (CurrentBeat.CustomerSteps != null)
                    customerPreview.Reset();
                if (CurrentBeat.Event == EventScene.None && beat.Event == EventScene.None &&
                    beat.CustomerSteps == null && ActiveState == beat.State)
                    employee.Replay(beat.State);
            }

            employee.gameObject.SetActive(beat.Event != EventScene.Escort);
            confetti?.Reset();
            selection = index;
            chapter = beat.Chapter;
            elapsed = 0f;
            hasSelection = true;
            ShowStation(beat.Station);
            handoffPose.Restore();
            droppedPose.Restore();
            drinkPose.Restore();
            stockSlipPose.Restore();
            stockSlipRelease = null;
            if (beat.Event != EventScene.None)
                eventPreview.Begin(beat.Event == EventScene.Escort);
            if (beat.CustomerSteps != null)
            {
                customerPreview ??= new CustomerPreview(this);
                customerPreview.Begin(beat.CustomerSteps, hasStandUp);
            }
            SetPlaying(true);
            ApplyPose(beat);
            if (beat.CustomerSteps != null) customerPreview.UpdateProps();
            return true;
        }

        private bool CanSelectBeat(Beat beat, out bool hasStandUp)
        {
            hasStandUp = false;
            if (beat.Event != EventScene.None)
            {
                eventPreview ??= new EmployeeEventPreview(transform, employee, actorHome, eventRoster);
                return beat.Event != EventScene.Escort || eventPreview.HasEscortCast;
            }

            // The employee is hidden during the police scene; capability checks need an active Animator.
            bool wasActive = employee.gameObject.activeSelf;
            if (!wasActive) employee.gameObject.SetActive(true);
            try
            {
                if (!employee.CanShow(beat.State)) return false;
                if (beat.CustomerSteps == null) return true;
                if (GetStation(Station.Handoff) == null || GetStation(Station.Bowl) == null) return false;
                hasStandUp = employee.CanShow(NpcAnimationState.DiningStandUp);
                foreach (var step in beat.CustomerSteps)
                    if (!employee.CanShow(CustomerPreview.MotionFor(beat.CustomerSteps, step.Action, hasStandUp)))
                        return false;
                return true;
            }
            finally
            {
                if (!wasActive) employee.gameObject.SetActive(false);
            }
        }

        private GameObject GetStation(Station station) => stationObjects != null && (int)station < stationObjects.Length
            ? stationObjects[(int)station] : null;

        private void ShowStation(Station station)
        {
            if (stationObjects != null)
                for (int i = 0; i < stationObjects.Length; i++)
                    if (stationObjects[i] != null)
                        stationObjects[i].SetActive(i == (int)station);
            if (receiver != null)
                receiver.gameObject.SetActive(station == Station.Handoff);
        }

        private void SetPlaying(bool value)
        {
            playing = value;
            employee.SetPaused(!value);
            if (receiver != null && receiver.gameObject.activeInHierarchy)
                receiver.SetPaused(!value);
            eventPreview?.SetPaused(!value);
        }

        private void Update()
        {
            if (!playing) return;

            Beat beat = CurrentBeat;
            elapsed = Mathf.Min(elapsed + Time.deltaTime, beat.Seconds);
            ApplyPose(beat);
            if (elapsed < beat.Seconds)
                return;

            if (!playAll || !SelectClip(selection + 1))
            {
                playAll = false;
                SetPlaying(false);
            }
        }

        private void ApplyPose(Beat beat)
        {
            if (beat.Event == EventScene.Escort)
            {
                eventPreview.SampleEscort(elapsed);
                return;
            }
            if (beat.Event == EventScene.Fire)
            {
                eventPreview.SampleFire(elapsed);
                return;
            }
            if (beat.CustomerSteps != null)
            {
                customerPreview.Sample(elapsed, beat.Seconds);
                return;
            }

            float progress = NormalizedProgress;
            float travelProgress = beat.State == NpcAnimationState.WalkFall
                ? NpcMistakeMotion.SampleWalkFallTravel(progress) : progress;
            Vector3 motion = beat.Travel * (travelProgress - 0.5f) * Vector3.right;
            Vector3 position = actorHome.position + motion;
            Quaternion direction = beat.Travel == 0f ? actorHome.rotation : Quaternion.LookRotation(Vector3.right);
            int station = (int)beat.Station;
            Transform contact = contactPoints != null && station < contactPoints.Length ? contactPoints[station] : null;
            if (beat.State == NpcAnimationState.StockSlip && stockSlipContact != null) contact = stockSlipContact;
            Vector3? contactPosition = contact != null ? contact.position : null;
            if (contactPosition.HasValue && beat.Station is Station.Shelf or Station.Ground or Station.Drain or Station.Handoff)
                direction = FaceWithRightShoulder(position, contactPosition.Value, direction);
            actor.SetPositionAndRotation(position, direction);
            employee.Show(beat.State, contactPosition, progress);
            if (receiver != null && receiver.gameObject.activeInHierarchy)
            {
                if (beat.Station == Station.Handoff && contactPosition.HasValue)
                    receiver.transform.rotation = FaceWithRightShoulder(receiver.transform.position, contactPosition.Value,
                        receiver.transform.rotation);
                receiver.Show(NpcAnimationState.Handoff, contactPosition,
                    Mathf.Clamp01((progress - 0.14f) * 1.15f));
            }
            if (beat.Station == Station.Celebration)
                confetti?.Sample(elapsed, beat.Seconds);
        }

        private static Quaternion FaceWithRightShoulder(Vector3 position, Vector3 contact, Quaternion fallback)
        {
            Vector3 toward = Vector3.ProjectOnPlane(contact - position, Vector3.up);
            if (toward.sqrMagnitude < 0.0001f)
                return fallback;
            return Quaternion.AngleAxis(-20f, Vector3.up) * Quaternion.LookRotation(toward);
        }

        private void OnEnable()
        {
            if (hasSelection && CurrentBeat.Event != EventScene.None)
            {
                eventPreview.Begin(CurrentBeat.Event == EventScene.Escort);
                ApplyPose(CurrentBeat);
                SetPlaying(playing);
            }
            if (hasSelection && CurrentBeat.Station == Station.Celebration)
                confetti?.Resume(elapsed, CurrentBeat.Seconds);
        }

        private void OnDisable()
        {
            confetti?.Hide();
            eventPreview?.Hide();
        }

        private void OnDestroy() => eventPreview?.Release();

        private void LateUpdate()
        {
            if (!hasSelection) return;

            if (CurrentBeat.Event == EventScene.Escort)
            {
                eventPreview.UpdateEscortProps();
                return;
            }

            if (CurrentBeat.CustomerSteps != null)
            {
                customerPreview.UpdateProps();
                return;
            }

            float progress = NormalizedProgress;
            switch (CurrentBeat.Station)
            {
                case Station.Phone:
                    phonePose.Follow(employee);
                    break;
                case Station.Handoff:
                    handoffPose.Follow(progress < 0.58f ? employee : receiver);
                    break;
                case Station.Ground when progress >= 0.52f:
                    droppedPose.Follow(employee);
                    break;
                case Station.Drink when progress >= 0.2f && progress < 0.85f:
                    drinkPose.Follow(employee);
                    break;
                case Station.Drink:
                    drinkPose.Restore();
                    break;
                case Station.Shelf when ActiveState == NpcAnimationState.StockSlip:
                    UpdateStockSlipProp(progress);
                    break;
            }
        }

        private void UpdateStockSlipProp(float progress)
        {
            float releaseProgress = NpcMistakeMotion.StockReleaseProgress;
            if (progress < releaseProgress)
            {
                stockSlipPose.Follow(employee, 0.08f);
                return;
            }

            if (!stockSlipRelease.HasValue)
            {
                if (!stockSlipPose.TryRead(out Pose held)) return;
                stockSlipRelease = held;
            }

            float secondsSinceRelease = elapsed - CurrentBeat.Seconds * releaseProgress;
            Vector3 outward = -actor.forward + actor.right * 0.30f;
            stockSlipPose.Set(NpcMistakeMotion.SampleDroppedProduct(stockSlipRelease.Value, outward,
                secondsSinceRelease, actorHome.position.y + 0.075f));
        }

        private void OnGUI()
        {
            titleStyle ??= new GUIStyle(GUI.skin.label) { fontSize = 16, fontStyle = FontStyle.Bold };
            float width = Mathf.Min(308f, Screen.width - 24f);
            float height = Mathf.Min(510f, Screen.height - 24f);
            GUILayout.BeginArea(new Rect(12f, 12f, width, height), GUI.skin.box);
            GUILayout.Label("Store animation preview", titleStyle);
            chapter = GUILayout.SelectionGrid(chapter, Chapters, 3);
            scroll = GUILayout.BeginScrollView(scroll);
            for (int i = 0; i < Beats.Length; i++)
                if (Beats[i].Chapter == chapter && GUILayout.Button(Beats[i].Label))
                {
                    playAll = false;
                    SelectClip(i);
                }
            GUILayout.EndScrollView();
            Beat beat = CurrentBeat;
            GUILayout.Label($"{Chapters[beat.Chapter]}  /  {beat.Label}");
            if (beat.CustomerSteps != null)
                GUILayout.Label(customerPreview.StepLabel);
            if (beat.Event != EventScene.None)
                GUILayout.Label(eventPreview.StepLabel);
            GUILayout.Label($"{elapsed:0.0} / {beat.Seconds:0.0} sec");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Play all"))
                playAll = SelectClip(0);
            if (GUILayout.Button(playing ? "Pause" : "Play"))
            {
                if (elapsed >= CurrentBeat.Seconds) SelectClip(selection);
                else SetPlaying(!playing);
            }
            if (GUILayout.Button("Replay"))
            {
                playAll = false;
                SelectClip(selection);
            }
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }
    }
}
