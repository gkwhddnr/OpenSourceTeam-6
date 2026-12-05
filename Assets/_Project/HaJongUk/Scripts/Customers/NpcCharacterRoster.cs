using System;
using UnityEngine;
using UnityEngine.AI;

namespace OpenSourceTeam6.Customers.Unity
{
    public enum NpcSpecialRole { None, Thief, Arsonist, Inspector, Police }

    [CreateAssetMenu(menuName = "HaJongUk/NPC Character Roster")]
    public sealed class NpcCharacterRoster : ScriptableObject
    {
        [Serializable]
        private struct SpecialCharacterGroup
        {
            public NpcSpecialRole role;
            public GameObject[] prefabs;
        }

        [SerializeField] private GameObject[] characterPrefabs = Array.Empty<GameObject>();
        [SerializeField] private RuntimeAnimatorController animatorController;
        [SerializeField] private SpecialCharacterGroup[] specialCharacters = Array.Empty<SpecialCharacterGroup>();

        public int Count => characterPrefabs?.Length ?? 0;

        public NpcCharacterAnimation ApplyRandom(Transform owner, NpcCharacterAnimation fallback) =>
            ApplyFromGroup(owner, fallback, characterPrefabs, excludeSpecial: true);

        public NpcCharacterAnimation ApplySpecial(Transform owner, NpcCharacterAnimation fallback, NpcSpecialRole role) =>
            ApplyFromGroup(owner, fallback, GetSpecialPrefabs(role), excludeSpecial: false);

        public bool HasSpecialRole(NpcSpecialRole role)
        {
            var prefabs = GetSpecialPrefabs(role);
            return animatorController != null && prefabs != null && Array.Exists(prefabs, HasHumanoidAvatar);
        }

        private NpcCharacterAnimation ApplyFromGroup(Transform owner, NpcCharacterAnimation fallback,
            GameObject[] group, bool excludeSpecial)
        {
            if (owner == null || animatorController == null || group == null || group.Length == 0)
                return fallback;

            var previousVisual = fallback != null ? FindVisualRoot(owner, fallback.transform) : null;
            if (fallback != null && previousVisual == null)
                return fallback;

            GameObject source = SelectPrefab(group, excludeSpecial);
            return source != null ? ReplaceVisual(owner, previousVisual, source) : fallback;
        }

        private GameObject SelectPrefab(GameObject[] group, bool excludeSpecial)
        {
            int first = UnityEngine.Random.Range(0, group.Length);
            for (int offset = 0; offset < group.Length; offset++)
            {
                var source = group[(first + offset) % group.Length];
                if (source != null && (!excludeSpecial || !IsSpecialPrefab(source)) && HasHumanoidAvatar(source))
                    return source;
            }
            return null;
        }

        private NpcCharacterAnimation ReplaceVisual(Transform owner, Transform previousVisual, GameObject source)
        {
            var slot = new GameObject("Character Visual");
            // Configure the borrowed skin before its vendor behaviours can start.
            slot.SetActive(false);
            slot.transform.SetParent(owner, false);
            if (previousVisual != null)
                slot.transform.SetLocalPositionAndRotation(previousVisual.localPosition, previousVisual.localRotation);

            var visual = Instantiate(source, slot.transform, false);
            visual.name = source.name;
            visual.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            DisableImportedMovement(visual);

            var animator = visual.GetComponentInChildren<Animator>(true);
            animator.runtimeAnimatorController = animatorController;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            animator.enabled = true;

            if (!animator.TryGetComponent(out NpcCharacterAnimation presenter))
                presenter = animator.gameObject.AddComponent<NpcCharacterAnimation>();

            if (previousVisual != null)
            {
                previousVisual.gameObject.SetActive(false);
                Destroy(previousVisual.gameObject);
            }
            slot.SetActive(true);
            return presenter;
        }

        private GameObject[] GetSpecialPrefabs(NpcSpecialRole role)
        {
            if (role != NpcSpecialRole.None)
                foreach (var group in specialCharacters)
                    if (group.role == role)
                        return group.prefabs;

            return null;
        }

        private static readonly string[] ReservedSpecialPrefabNames =
        {
            "man_ninja",
            "woman_ninja",
            "man_hazard",
            "woman_hazard",
            "man_police",
            "woman_police"
        };

        private bool IsSpecialPrefab(GameObject prefab)
        {
            if (prefab != null)
            {
                string prefabName = prefab.name;
                for (int i = 0; i < ReservedSpecialPrefabNames.Length; i++)
                {
                    if (prefabName.IndexOf(ReservedSpecialPrefabNames[i], StringComparison.OrdinalIgnoreCase) >= 0)
                        return true;
                }
            }

            foreach (var group in specialCharacters)
                if (group.role != NpcSpecialRole.None && group.prefabs != null &&
                    Array.IndexOf(group.prefabs, prefab) >= 0)
                    return true;

            return false;
        }

        private static bool HasHumanoidAvatar(GameObject prefab)
        {
            var animator = prefab != null ? prefab.GetComponentInChildren<Animator>(true) : null;
            return animator != null && animator.avatar != null && animator.avatar.isHuman && animator.avatar.isValid;
        }

        private static Transform FindVisualRoot(Transform owner, Transform visual)
        {
            if (visual == owner || !visual.IsChildOf(owner))
                return null;

            while (visual.parent != owner)
                visual = visual.parent;
            return visual;
        }

        private static void DisableImportedMovement(GameObject visual)
        {
            foreach (var behaviour in visual.GetComponentsInChildren<Behaviour>(true))
                if (behaviour != null && (behaviour is NavMeshAgent ||
                    behaviour.GetType().Name.EndsWith("_WanderScript", StringComparison.Ordinal)))
                    behaviour.enabled = false;

            foreach (var collider in visual.GetComponentsInChildren<Collider>(true))
                collider.enabled = false;

            foreach (var body in visual.GetComponentsInChildren<Rigidbody>(true))
                body.isKinematic = true;
        }
    }
}
