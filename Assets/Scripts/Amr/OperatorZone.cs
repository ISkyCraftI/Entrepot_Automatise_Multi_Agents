using System;
using System.Collections;
using System.Linq;
using Entrepot.Convoyage;
using Entrepot.Modele;
using UnityEngine;

namespace Entrepot.Amr
{
    /// <summary>
    /// Opérateur de la zone robots (diagramme : OperatorZONE). Sans tâche, il a un comportement aléatoire
    /// (il se promène via HumanAgent). Le Scheduler lui confie deux tâches :
    /// <list type="bullet">
    /// <item>Chargement : prendre un carton sur le carrousel et le ranger dans l'étagère d'un emplacement de chargement.</item>
    /// <item>Expédition : prendre dans l'étagère amenée par un robot le carton d'une commande et le poser sur la table.</item>
    /// </list>
    /// </summary>
    public sealed class OperatorZone : Operator
    {
        [SerializeField] private float _handlingTime = 0.8f;
        [SerializeField] private float _waitCartonTimeout = 40f;

        public int CartonsLoaded { get; private set; }
        public int CartonsShipped { get; private set; }

        public bool StartLoading(ShelfSlot slot, ConveyorLine carousel, Action<OperatorZone> done)
        {
            if (Busy) return false;
            Busy = true; CurrentTask = "Chargement";
            StartCoroutine(Loading(slot, carousel, done));
            return true;
        }

        private IEnumerator Loading(ShelfSlot slot, ConveyorLine carousel, Action<OperatorZone> done)
        {
            var stand = slot.OperatorPoint != null ? slot.OperatorPoint.position : slot.transform.position;
            yield return WalkTo(stand);
            var pick = slot.PickPoint != null ? slot.PickPoint.position : stand;
            yield return Face(pick);
            SetWorking(true);
            // Attendre qu'un carton passe devant soi.
            ConveyorItem carton = null;
            for (float t = 0f; t < _waitCartonTimeout && carton == null; t += Time.deltaTime)
            {
                foreach (var it in carousel.Items)
                {
                    var d = it.transform.position - pick; d.y = 0f;
                    if (d.magnitude < 0.35f) { carton = it; break; }
                }
                if (carton == null) yield return null;
            }
            if (carton != null)
            {
                carousel.Remove(carton);
                Grab(carton);
                yield return new WaitForSeconds(_handlingTime);
                var shelf = slot.Occupant;
                if (shelf != null) yield return Face(shelf.transform.position);
                // L'étagère peut être en cours d'échange par un robot : on attend qu'elle soit posée.
                for (float t = 0f; t < 60f && (slot.Occupant == null || slot.Occupant.IsFull || slot.Occupant.Carrier != null); t += Time.deltaTime) yield return null;
                shelf = slot.Occupant;
                if (shelf != null && !shelf.IsFull && shelf.Carrier == null)
                {
                    shelf.InUse = true;
                    yield return new WaitForSeconds(_handlingTime);
                    Holding = null;
                    shelf.TryStore(carton);
                    shelf.InUse = false;
                    CartonsLoaded++;
                }
                else
                {
                    // Pas d'étagère : on remet le carton sur le carrousel dès qu'il y a la place.
                    float s = carousel.ClosestS(pick);
                    while (!carousel.CanInsert(s)) yield return null;
                    Holding = null;
                    carousel.TryInsert(carton, s);
                }
            }
            slot.Staffed = false;
            EndTask();
            done?.Invoke(this);
        }

        public bool StartShipping(ShelfSlot exped, ProductType type, Transform table, Action<OperatorZone, bool> done)
        {
            if (Busy) return false;
            Busy = true; CurrentTask = "Expédition " + type;
            StartCoroutine(Shipping(exped, type, table, done));
            return true;
        }

        private IEnumerator Shipping(ShelfSlot exped, ProductType type, Transform table, Action<OperatorZone, bool> done)
        {
            var stand = exped.OperatorPoint != null ? exped.OperatorPoint.position : exped.transform.position;
            yield return WalkTo(stand);
            // Attendre que le robot ait posé l'étagère.
            for (float t = 0f; t < 180f && (exped.Occupant == null || exped.Occupant.Carrier != null); t += Time.deltaTime) yield return null;
            bool ok = false;
            var shelf = exped.Occupant;
            if (shelf != null)
            {
                yield return Face(shelf.transform.position);
                SetWorking(true);
                shelf.InUse = true;
                yield return new WaitForSeconds(_handlingTime * 2f);
                var carton = shelf.TakeCarton(type);
                shelf.InUse = false;
                if (carton != null)
                {
                    Grab(carton);
                    if (table != null) yield return Face(table.position);
                    yield return new WaitForSeconds(_handlingTime);
                    Holding = null;
                    carton.transform.SetParent(table, true);
                    if (table != null) carton.transform.position = table.position + Vector3.up * 0.02f;
                    Destroy(carton.gameObject, 4f);   // le carton part chez le client
                    CartonsShipped++;
                    ok = true;
                }
            }
            EndTask();
            done?.Invoke(this, ok);
        }
    }
}
