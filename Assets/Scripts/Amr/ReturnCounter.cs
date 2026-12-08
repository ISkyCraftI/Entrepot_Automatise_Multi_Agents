using System.Collections.Generic;
using UnityEngine;

namespace Entrepot.Amr
{
    /// <summary>Comptoir de rendu (expédition) : une table et N emplacements d'étagère devant elle.</summary>
    [DisallowMultipleComponent]
    public sealed class ReturnCounter : MonoBehaviour
    {
        [Tooltip("Dessus de la table, où l'opérateur pose les cartons expédiés.")]
        public Transform TableTop;
        public List<ShelfSlot> Slots = new List<ShelfSlot>();

        public int OrdersDone { get; set; }
        public int CartonsShipped { get; set; }
        public string Status { get; set; } = "libre";
    }
}
