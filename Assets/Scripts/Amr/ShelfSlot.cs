using UnityEngine;

namespace Entrepot.Amr
{
    /// <summary>Emplacement au sol pour une étagère mobile. Sa rotation (axe Y) donne l'orientation de la face avant.</summary>
    [DisallowMultipleComponent]
    public sealed class ShelfSlot : MonoBehaviour
    {
        public enum SlotKind { Chargement, Stockage, Expedition }

        public SlotKind Kind = SlotKind.Stockage;
        [Tooltip("Où se tient l'opérateur qui travaille sur l'étagère.")]
        public Transform OperatorPoint;
        [Tooltip("Chargement : point du carrousel où l'opérateur attrape les cartons.")]
        public Transform PickPoint;
        [Tooltip("Expédition : comptoir de rendu auquel appartient l'emplacement.")]
        public ReturnCounter Counter;
        [Tooltip("Rayon dans lequel le robot est considéré arrivé ; l'étagère est ensuite recalée au centre.")]
        public float Tolerance = 0.6f;
        [Tooltip("Taille de la zone de dépose (affichage).")]
        public Vector2 Size = new Vector2(1.5f, 1.5f);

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
            Gizmos.DrawWireCube(Vector3.zero, new Vector3(Size.x, 0.02f, Size.y));
            Gizmos.DrawLine(Vector3.zero, Vector3.forward * 0.6f);   // face avant
            Gizmos.matrix = Matrix4x4.identity;
        }
    }
}
