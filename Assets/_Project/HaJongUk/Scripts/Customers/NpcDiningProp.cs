using UnityEngine;

namespace OpenSourceTeam6.Customers.Unity
{
    internal sealed class NpcDiningProp
    {
        private static readonly int ColorProperty = Shader.PropertyToID("_Color");
        private static readonly int BaseColorProperty = Shader.PropertyToID("_BaseColor");

        private readonly float halfHeight;
        public GameObject Visual { get; }

        private NpcDiningProp(GameObject visual, float halfHeight)
        {
            Visual = visual;
            this.halfHeight = halfHeight;
        }

        // Copy only rendered geometry so a paid item cannot be treated as shelf stock on the table.
        public static NpcDiningProp Create(string name, GameObject source, float maxSize, Color fallbackColor,
            bool foldedFallback = false)
        {
            var visual = new GameObject(name);
            var geometry = new GameObject("외형").transform;
            geometry.SetParent(visual.transform, false);
            if (!TryCopyGeometry(source, geometry, out Bounds bounds))
            {
                var fold = foldedFallback ? new Vector3(1f, 0.27f, 0.63f) : new Vector3(0.64f, 1f, 0.57f);
                bounds = AddFallbackPart(geometry, Vector3.zero, fold, Quaternion.identity, fallbackColor);
                if (foldedFallback)
                {
                    bounds.Encapsulate(AddFallbackPart(geometry, new Vector3(0.22f, 0.08f, 0.04f),
                        new Vector3(0.55f, 0.21f, 0.49f), Quaternion.Euler(8f, -18f, 10f), fallbackColor * 0.82f));
                }
            }

            float diameter = Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z));
            float scale = maxSize / Mathf.Max(0.001f, diameter);
            geometry.localScale = Vector3.one * scale;
            geometry.localPosition = -bounds.center * scale;
            return new NpcDiningProp(visual, bounds.extents.y * scale);
        }

        public void Place(Transform anchor, Vector3 position)
        {
            Visual.transform.SetParent(anchor, true);
            Visual.transform.SetPositionAndRotation(position + anchor.up * halfHeight, anchor.rotation);
        }

        public void Hold(Transform carrier, NpcCharacterAnimation animation, Vector3 fallbackOffset)
        {
            Transform hand = animation != null ? animation.RightHand : null;
            if (hand != null && animation.TryGetRightHandGrip(halfHeight, out Pose grip))
            {
                if (Visual.transform.parent != hand)
                    Visual.transform.SetParent(hand, true);
                Visual.transform.SetPositionAndRotation(grip.position, grip.rotation);
            }
            else
            {
                if (Visual.transform.parent != carrier)
                    Visual.transform.SetParent(carrier, true);
                Visual.transform.SetLocalPositionAndRotation(fallbackOffset, Quaternion.identity);
            }
        }

        public void Release() => DestroyVisual(Visual);

        public static void DestroyVisual(GameObject visual)
        {
            if (visual == null)
                return;

            visual.SetActive(false);
            Object.Destroy(visual);
        }

        private static bool TryCopyGeometry(GameObject source, Transform parent, out Bounds bounds)
        {
            bounds = default;
            if (source == null)
                return false;

            bool found = false;
            Transform sourceRoot = source.transform;
            Quaternion inverseRotation = Quaternion.Inverse(sourceRoot.rotation);
            foreach (MeshFilter sourceFilter in source.GetComponentsInChildren<MeshFilter>(true))
            {
                if (sourceFilter.sharedMesh == null || !sourceFilter.TryGetComponent(out MeshRenderer sourceRenderer))
                    continue;
                if (IsClearFoodPackage(sourceFilter.gameObject, sourceRenderer))
                    continue;

                GameObject part = new GameObject(sourceFilter.gameObject.name);
                Transform partTransform = part.transform;
                Transform sourceTransform = sourceFilter.transform;
                partTransform.SetParent(parent, false);
                partTransform.SetLocalPositionAndRotation(inverseRotation * (sourceTransform.position - sourceRoot.position),
                    inverseRotation * sourceTransform.rotation);
                partTransform.localScale = sourceTransform.lossyScale;
                part.AddComponent<MeshFilter>().sharedMesh = sourceFilter.sharedMesh;
                MeshRenderer renderer = part.AddComponent<MeshRenderer>();
                renderer.sharedMaterials = sourceRenderer.sharedMaterials;
                if (found)
                    bounds.Encapsulate(renderer.bounds);
                else
                    bounds = renderer.bounds;
                found = true;
            }
            return found;
        }

        private static bool IsClearFoodPackage(GameObject obj, MeshRenderer renderer)
        {
            if (obj != null && obj.name.IndexOf("FoodClearPackage", System.StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            if (renderer == null) return false;
            Material[] mats = renderer.sharedMaterials;
            if (mats == null) return false;
            for (int i = 0; i < mats.Length; i++)
            {
                if (mats[i] != null && mats[i].name.IndexOf("FoodClearPackage", System.StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        private static Bounds AddFallbackPart(Transform parent, Vector3 position, Vector3 scale,
            Quaternion rotation, Color color)
        {
            var part = GameObject.CreatePrimitive(PrimitiveType.Cube);
            part.name = "포장";
            part.transform.SetParent(parent, false);
            part.transform.SetLocalPositionAndRotation(position, rotation);
            part.transform.localScale = scale;
            var collider = part.GetComponent<Collider>();
            collider.enabled = false;
            Object.Destroy(collider);

            color.a = 1f;
            var colorBlock = new MaterialPropertyBlock();
            colorBlock.SetColor(ColorProperty, color);
            colorBlock.SetColor(BaseColorProperty, color);
            Renderer renderer = part.GetComponent<Renderer>();
            renderer.SetPropertyBlock(colorBlock);
            return renderer.bounds;
        }
    }
}
