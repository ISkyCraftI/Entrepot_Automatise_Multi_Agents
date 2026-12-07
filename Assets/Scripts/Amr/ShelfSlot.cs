using UnityEngine;

namespace Entrepot.Amr
{
    /// <summary>Emplacement au sol pour une étagère mobile.</summary>
    [DisallowMultipleComponent]
    public sealed class ShelfSlot : MonoBehaviour
    {
        public enum SlotKind { Chargement, Stockage, Expedition }

        public SlotKind Kind = SlotKind.Stockage;
        [Tooltip("Où se tient l'opérateur qui travaille sur l'étagère (chargement : face au carrousel).")]
        public Transform OperatorPoint;
        [Tooltip("Chargement : point du carrousel où l'opérateur attrape les cartons.")]
        public Transform PickPoint;

        public Shelf Occupant { get; internal set; }
        /// <summary>Un robot est en route pour poser une étagère ici.</summary>
        public bool Reserved { get; set; }
        /// <summary>Un opérateur est affecté à cet emplacement.</summary>
        public bool Staffed { get; set; }

        public bool IsFree => Occupant == null && !Reserved;

        private void OnDrawGizmos()
        {
            Gizmos.color = Kind == SlotKind.Chargement ? new Color(1f, 0.6f, 0f) : Kind == SlotKind.Expedition ? Color.magenta : new Color(0.2f, 0.7f, 1f);
            Gizmos.matrix = Matrix4x4.TRS(transform.position + Vector3.up * 0.01f, transform.rotation, Vector3.one);
            Gizmos.DrawWireCube(Vector3.zero, new Vector3(1.0f, 0.02f, 1.0f));
            Gizmos.matrix = Matrix4x4.identity;
        }
    }
}
