using UnityEngine;

namespace OpenSourceTeam6.Customers.Unity
{
    public readonly struct NpcStockPlacement
    {
        public readonly Renderer Product;
        public readonly Vector3 StandPosition;
        public readonly Vector3 ShelfContact;
        public readonly Quaternion Facing;

        public NpcStockPlacement(Renderer product, Vector3 standPosition, Vector3 shelfContact, Quaternion facing)
        {
            Product = product;
            StandPosition = standPosition;
            ShelfContact = shelfContact;
            Facing = facing;
        }
    }
}
