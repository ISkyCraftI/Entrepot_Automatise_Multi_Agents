using System;
using System.Collections.Generic;
using System.Linq;
using Entrepot.Convoyage;
using Entrepot.Modele;
using UnityEngine;
using UnityEngine.AI;

namespace Entrepot.Amr
{
    /// <summary>
    /// Étagère mobile (8 cases, 2 par niveau). Les cartons sont posés sur le plateau du niveau,
    /// grand côté dans la profondeur de l'étagère. Les produits de l'étagère sont ceux de ses cartons.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Shelf : MonoBehaviour
    {
        private Transform[] _cases = Array.Empty<Transform>();
        private ConveyorItem[] _cartons = Array.Empty<ConveyorItem>();
        private NavMeshObstacle _obstacle;

        /// <summary>Emplacement au sol où l'étagère est posée (null si elle est portée).</summary>
        public ShelfSlot Slot { get; internal set; }
        /// <summary>Robot qui porte l'étagère (null si elle est posée).</summary>
        public Turtle Carrier { get; internal set; }
        /// <summary>Un robot doit venir la chercher : personne d'autre ne la prend.</summary>
        public bool Reserved { get; set; }
        /// <summary>Un opérateur travaille dessus (chargement ou prélèvement).</summary>
        public bool InUse { get; set; }

        public int Capacity => _cases.Length;
        public int CartonCount => _cartons.Count(c => c != null);
        public bool IsFull => Capacity > 0 && CartonCount >= Capacity;
        public bool IsEmpty => CartonCount == 0;
        public bool IsAvailable => !Reserved && !InUse && Carrier == null;

        /// <summary>Produits de l'étagère (diagramme : Shelf.products).</summary>
        public IEnumerable<Product> Products => _cartons.Where(c => c != null).SelectMany(c => c.Products);

        private void Awake()
        {
            _cases = GetComponentsInChildren<Transform>().Where(t => t.name.StartsWith("Case", StringComparison.Ordinal))
                                                          .OrderBy(t => t.name).ToArray();
            _cartons = new ConveyorItem[_cases.Length];
            _obstacle = GetComponentInChildren<NavMeshObstacle>();
        }

        /// <summary>Axe de profondeur (vers la face avant où sont les repères de case).</summary>
        private Vector3 DepthAxis()
        {
            if (_cases.Length == 0) return transform.forward;
            var d = _cases[0].position - transform.position; d.y = 0f;
            var lateral = Vector3.Cross(Vector3.up, d).normalized;
            if (_cases.Length > 1)
            {
                var pair = _cases[1].position - _cases[0].position; pair.y = 0f;
                lateral = pair.normalized;
            }
            var depth = Vector3.Cross(lateral, Vector3.up).normalized;
            return Vector3.Dot(depth, d) >= 0f ? depth : -depth;
        }

        public Vector3 CasePosition(int i)
        {
            var c = _cases[i];
            var depth = DepthAxis();
            var off = c.position - transform.position; off.y = 0f;
            off -= depth * Vector3.Dot(off, depth);   // on garde le décalage latéral seulement
            var p = transform.position + off;
            return new Vector3(p.x, c.position.y + 0.07f, p.z);
        }

        /// <summary>Range un carton dans la première case libre. false si l'étagère est pleine.</summary>
        public bool TryStore(ConveyorItem carton)
        {
            for (int i = 0; i < _cartons.Length; i++)
            {
                if (_cartons[i] != null) continue;
                _cartons[i] = carton;
                carton.transform.SetParent(transform, true);
                carton.transform.position = CasePosition(i);
                carton.transform.rotation = Quaternion.LookRotation(DepthAxis(), Vector3.up) * carton.BaseRotation;
                return true;
            }
            return false;
        }

        /// <summary>Retire le premier carton qui contient un produit du type demandé (null si aucun).</summary>
        public ConveyorItem TakeCarton(ProductType type)
        {
            for (int i = 0; i < _cartons.Length; i++)
            {
                var c = _cartons[i];
                if (c == null || !c.Products.Any(p => p.Type == type)) continue;
                _cartons[i] = null;
                c.transform.SetParent(null, true);
                return c;
            }
            return null;
        }

        /// <summary>Nombre de cartons qui contiennent au moins un produit du type demandé.</summary>
        public int CountCartons(ProductType type) => _cartons.Count(c => c != null && c.Products.Any(p => p.Type == type));

        public bool Contains(ProductType type) => _cartons.Any(c => c != null && c.Products.Any(p => p.Type == type));

        /// <summary>Obstacle NavMesh : creuse la NavMesh quand l'étagère est posée et libre.</summary>
        public void SetObstacle(bool carve)
        {
            if (_obstacle == null) return;
            _obstacle.enabled = carve;
        }
    }
}
