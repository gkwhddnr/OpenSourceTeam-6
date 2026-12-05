using System.Collections.Generic;
using UnityEngine;

namespace EmployeeVoice
{
    [DisallowMultipleComponent]
    public sealed class StreetBackdrop : MonoBehaviour
    {
        [SerializeField] private Renderer roadTowardPositiveX;
        [SerializeField] private Renderer roadTowardNegativeX;
        [SerializeField] private Renderer oppositeSidewalk;
        [SerializeField] private GameObject passengerCar;
        [SerializeField] private GameObject truck;
        [SerializeField] private GameObject[] pedestrians;

        private static readonly int PaintColor = Shader.PropertyToID("_BaseColor");
        private static readonly int Walk = Animator.StringToHash("Base Layer.Walk");
        private static readonly Color32[] CarColors =
        {
            new Color32(51, 91, 131, 255), new Color32(164, 64, 51, 255), new Color32(221, 222, 215, 255),
            new Color32(54, 59, 65, 255), new Color32(81, 122, 106, 255), new Color32(198, 155, 76, 255)
        };

        private sealed class Route
        {
            public readonly Bounds Bounds;
            public readonly float Z, Direction;
            public readonly bool Walking;
            public readonly List<Actor> Active = new List<Actor>(2);
            public float UntilSpawn;

            public Route(Bounds bounds, float laneFraction, float direction, bool walking)
            {
                Bounds = bounds;
                Z = Mathf.Lerp(bounds.min.z, bounds.max.z, laneFraction);
                Direction = direction;
                Walking = walking;
            }

            public float StartX => Direction > 0 ? Bounds.min.x : Bounds.max.x;
            public float EndX => Direction > 0 ? Bounds.max.x : Bounds.min.x;
        }

        private struct Actor
        {
            public Transform Transform;
            public float Speed;
            public float HalfLength;
        }

        // Background traffic has its own random stream so it cannot affect the simulation.
        private readonly System.Random random = new System.Random();
        private readonly List<Route> routes = new List<Route>(6);
        private readonly RaycastHit[] sightlineHits = new RaycastHit[16];
        private MaterialPropertyBlock paint;
        private int nextVehicle;
        private Camera lastView;
        private Vector3 lastSearchPosition;
        private Quaternion lastSearchRotation;
        private float nextSightlineSearch;
        private bool foundVisibleVehicle;
        private bool foundVisiblePedestrian;

        private void OnEnable()
        {
            if (Application.isPlaying) TryInitializeRoutes();
        }

        private bool TryInitializeRoutes()
        {
            if (!roadTowardPositiveX || !roadTowardNegativeX || !oppositeSidewalk ||
                !passengerCar || !truck || pedestrians == null || pedestrians.Length == 0) return false;

            paint = new MaterialPropertyBlock();
            nextVehicle = 0;
            AddRoadLanes(roadTowardPositiveX.bounds, 1f);
            AddRoadLanes(roadTowardNegativeX.bounds, -1f);
            routes.Add(new Route(oppositeSidewalk.bounds, .34f, 1f, true));
            routes.Add(new Route(oppositeSidewalk.bounds, .67f, -1f, true));

            foreach (Route route in routes)
            {
                if (route.Walking || route.Z < route.Bounds.center.z)
                {
                    float openingSpread = Mathf.Min(4f, route.Bounds.extents.x * .5f);
                    Spawn(route, route.Bounds.center.x + Range(-openingSpread, openingSpread));
                }
                route.UntilSpawn = NextInterval(route);
            }
            return true;
        }

        private void AddRoadLanes(Bounds bounds, float direction)
        {
            routes.Add(new Route(bounds, .25f, direction, false));
            routes.Add(new Route(bounds, .75f, direction, false));
        }

        private void Update()
        {
            if (routes.Count == 0 && !TryInitializeRoutes()) return;
            float elapsed = Time.deltaTime;
            if (elapsed <= 0f) return;

            foreach (Route route in routes)
            {
                for (int i = route.Active.Count - 1; i >= 0; i--)
                {
                    Actor actor = route.Active[i];
                    if (!actor.Transform)
                    {
                        route.Active.RemoveAt(i);
                        continue;
                    }
                    Vector3 position = actor.Transform.position;
                    position.x += route.Direction * actor.Speed * elapsed;
                    if ((position.x - route.EndX) * route.Direction > actor.HalfLength)
                    {
                        Destroy(actor.Transform.gameObject);
                        route.Active.RemoveAt(i);
                        continue;
                    }
                    actor.Transform.position = position;
                }

                route.UntilSpawn -= elapsed;
                int capacity = route.Walking ? 2 : 1;
                if (route.UntilSpawn > 0f || route.Active.Count >= capacity) continue;
                Spawn(route, route.StartX);
                route.UntilSpawn = NextInterval(route);
            }
        }

        private void LateUpdate()
        {
            Camera view = Camera.main;
            if (!view || routes.Count == 0) return;
            if (view != lastView)
            {
                lastView = view;
                foundVisibleVehicle = foundVisiblePedestrian = false;
                nextSightlineSearch = 0f;
            }
            if (foundVisibleVehicle && foundVisiblePedestrian) return;
            if (Time.unscaledTime < nextSightlineSearch) return;

            view.transform.GetPositionAndRotation(out Vector3 position, out Quaternion rotation);
            if (nextSightlineSearch > 0f && (position - lastSearchPosition).sqrMagnitude < .01f &&
                Quaternion.Angle(rotation, lastSearchRotation) < 1f) return;
            lastSearchPosition = position;
            lastSearchRotation = rotation;
            nextSightlineSearch = Time.unscaledTime + .3f;

            // The first-person camera can start on the counter manual. Wait until it can
            // see the street before placing an opening actor in an unobstructed lane.
            foreach (Route route in routes)
            {
                if (route.Walking ? foundVisiblePedestrian : foundVisibleVehicle) continue;
                if (route.Active.Count == 0)
                {
                    if ((route.Walking || route.Z < route.Bounds.center.z) && TryFindVisibleStart(view, route, out float start))
                    {
                        Spawn(route, start);
                        route.UntilSpawn = NextInterval(route);
                        MarkVisible(route);
                    }
                    continue;
                }
                Transform actor = route.Active[0].Transform;
                if (!actor) continue;
                if (IsVisible(view, actor.position + Vector3.up * SightHeight(route)))
                {
                    MarkVisible(route);
                    continue;
                }
                if (!TryFindVisibleStart(view, route, out float x)) continue;

                Vector3 actorPosition = actor.position;
                actorPosition.x = x;
                actor.position = actorPosition;
                MarkVisible(route);
            }
        }

        private void MarkVisible(Route route)
        {
            if (route.Walking) foundVisiblePedestrian = true;
            else foundVisibleVehicle = true;
        }

        private bool TryFindVisibleStart(Camera view, Route route, out float x)
        {
            float center = route.Bounds.center.x + route.Direction * .5f;
            var point = new Vector3(center, route.Bounds.max.y + SightHeight(route), route.Z);
            float extent = route.Bounds.extents.x;
            for (float distance = 0f; distance <= extent; distance += .5f)
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    point.x = center + distance * side;
                    if (point.x < route.Bounds.min.x + 3f || point.x > route.Bounds.max.x - 3f) continue;
                    if (!IsVisible(view, point)) continue;
                    x = point.x;
                    return true;
                }
            }
            x = 0f;
            return false;
        }

        private bool IsVisible(Camera view, Vector3 point)
        {
            Vector3 viewport = view.WorldToViewportPoint(point);
            if (viewport.z <= view.nearClipPlane || viewport.z >= view.farClipPlane ||
                viewport.x < .06f || viewport.x > .94f || viewport.y < .06f || viewport.y > .94f)
                return false;

            Vector3 ray = point - view.transform.position;
            int count = Physics.RaycastNonAlloc(view.transform.position, ray.normalized, sightlineHits,
                ray.magnitude, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = sightlineHits[i];
                if (hit.distance < .08f) continue;
                // The storefront panes block movement but are transparent in the game view.
                if (hit.collider.name.StartsWith("Window_Glass_", System.StringComparison.Ordinal)) continue;
                return false;
            }
            return true;
        }

        private static float SightHeight(Route route) => route.Walking ? 1.25f : 1.02f;

        private void Spawn(Route route, float x)
        {
            bool isTruck = !route.Walking && nextVehicle++ % 4 == 1;
            GameObject template = route.Walking ? pedestrians[random.Next(pedestrians.Length)] : isTruck ? truck : passengerCar;
            if (!template) return;
            float y = route.Walking ? Mathf.Max(0f, route.Bounds.max.y) : route.Bounds.max.y;
            var position = new Vector3(x, y + .015f, route.Z);
            var rotation = Quaternion.LookRotation(Vector3.right * route.Direction);
            GameObject instance = Instantiate(template, position, rotation, transform);
            instance.name = route.Walking ? "Background pedestrian" : isTruck ? "Background truck" : "Background car";
            instance.SetActive(true);

            float speed = route.Walking ? Range(1.25f, 1.65f) : Range(7f, 11f);
            if (route.Walking)
            {
                var animator = instance.GetComponentInChildren<Animator>();
                if (animator && animator.HasState(0, Walk))
                {
                    animator.speed = speed / 1.45f;
                    animator.Play(Walk, 0, Range(0f, 1f));
                }
            }
            else
            {
                Transform body = instance.transform.Find("Paint");
                Color color = CarColors[random.Next(CarColors.Length)];
                paint.SetColor(PaintColor, color);
                foreach (Renderer panel in body.GetComponentsInChildren<Renderer>())
                    panel.SetPropertyBlock(paint);
            }

            route.Active.Add(new Actor
            {
                Transform = instance.transform,
                Speed = speed,
                HalfLength = route.Walking ? .35f : isTruck ? 2.9f : 1.95f
            });
        }

        private float NextInterval(Route route) => route.Walking ? Range(10f, 17f) : Range(7f, 13f);
        private float Range(float minimum, float maximum) => Mathf.Lerp(minimum, maximum, (float)random.NextDouble());

        private void OnDisable()
        {
            foreach (Route route in routes)
                foreach (Actor actor in route.Active)
                    if (actor.Transform) Destroy(actor.Transform.gameObject);
            routes.Clear();
            lastView = null;
        }
    }
}
