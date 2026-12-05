using UnityEngine;

namespace OpenSourceTeam6.Customers.Unity
{
    [DisallowMultipleComponent]
    public sealed class NpcDiningWasteBin : MonoBehaviour
    {
        [SerializeField, Min(1)] private int capacity = 5;
        [SerializeField] private Transform servicePosition;
        [SerializeField] private GameObject overflowEffect;

        public int Capacity => Mathf.Max(1, capacity);
        public int WrapperCount { get; private set; }
        public bool IsOverflowing => WrapperCount > Capacity;
        public Transform ServicePosition => servicePosition;

        private void Awake() => UpdateOverflowEffect();

        public void AddWrapper()
        {
            if (WrapperCount < int.MaxValue) WrapperCount++;
            UpdateOverflowEffect();
        }

        public void Empty()
        {
            WrapperCount = 0;
            UpdateOverflowEffect();
        }

        private void UpdateOverflowEffect()
        {
            if (overflowEffect != null && overflowEffect.activeSelf != IsOverflowing)
                overflowEffect.SetActive(IsOverflowing);
        }
    }
}
