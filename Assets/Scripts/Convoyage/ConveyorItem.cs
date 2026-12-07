using System.Collections.Generic;
using Entrepot.Modele;
using UnityEngine;

namespace Entrepot.Convoyage
{
    /// <summary>
    /// Charge transportée par le réseau de convoyage (bac ou carton).
    /// Le « devant » de la charge (grand côté) est son axe +Z de base : il suit le sens du tapis.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ConveyorItem : MonoBehaviour
    {
        public enum ItemKind { Bac, Carton }

        public ItemKind Kind;
        [Tooltip("Index du poste de destination (bacs). -1 = aucun.")]
        public int Destination = -1;
        [Tooltip("Nombre d'articles dans un carton.")]
        public int Contents;
        /// <summary>Produits rangés dans un carton.</summary>
        public List<Product> Products = new List<Product>();

        /// <summary>Ligne qui porte la charge (null si elle n'est sur aucune ligne).</summary>
        public ConveyorLine Line { get; internal set; }
        /// <summary>Abscisse curviligne sur la ligne (m).</summary>
        public float S { get; internal set; }
        /// <summary>Nombre de tours faits sur une ligne en boucle.</summary>
        public int Laps { get; internal set; }
        /// <summary>Rotation de la charge quand le tapis va vers +Z.</summary>
        public Quaternion BaseRotation { get; internal set; } = Quaternion.identity;
        internal bool HasBaseRotation;

        public static ConveyorItem Attach(GameObject go, ItemKind kind)
        {
            var it = go.GetComponent<ConveyorItem>();
            if (it == null) it = go.AddComponent<ConveyorItem>();
            it.Kind = kind;
            if (!it.HasBaseRotation) { it.BaseRotation = go.transform.rotation; it.HasBaseRotation = true; }
            return it;
        }
    }
}
