using System;
using System.Collections;
using Entrepot.Convoyage;
using UnityEngine;

namespace Entrepot.Amr
{
    /// <summary>Rôles des humains de la zone robots.</summary>
    public enum HumanRole { Chargement, Expedition }

    /// <summary>
    /// Opérateur de la zone robots (diagramme : OperatorZONE). Il a un rôle principal et un rôle secondaire :
    /// quand il est libre, il demande au Scheduler une tâche de son rôle principal, sinon de son rôle secondaire,
    /// sinon il a un comportement aléatoire (il se promène via HumanAgent).
    /// <list type="bullet">
    /// <item>Chargement : prendre un carton sur le carrousel et le ranger dans l'étagère d'un emplacement de chargement.</item>
    /// <item>Expédition : au comptoir de rendu, prendre dans l'étagère amenée par un robot le carton de la commande.</item>
    /// </list>
    /// </summary>
    public sealed class OperatorZone : Operator
    {
        [SerializeField] private HumanRole _primaryRole = HumanRole.Chargement;
        [SerializeField] private HumanRole _secondaryRole = HumanRole.Expedition;
        [SerializeField] private float _handlingTime = 0.8f;
        [SerializeField] private float _waitCartonTimeout = 40f;

        public HumanRole PrimaryRole { get => _primaryRole; set => _primaryRole = value; }
        public HumanRole SecondaryRole { get => _secondaryRole; set => _secondaryRole = value; }
        public int CartonsLoaded { get; private set; }
        public int CartonsShipped { get; private set; }
        public float ShippingWaitTime { get; private set; }
        public bool OnSecondaryRole { get; private set; }

        private float _poll;

        protected override void Update()
        {
            base.Update();
            if (Busy || Walker.IsDown || Scheduler.Instance == null) return;
            _poll -= Time.deltaTime;
            if (_poll > 0f) return;
            _poll = 0.5f;
            if (Scheduler.Instance.TryClaim(_primaryRole, this)) { OnSecondaryRole = false; return; }
            if (_secondaryRole != _primaryRole && Scheduler.Instance.TryClaim(_secondaryRole, this)) OnSecondaryRole = true;
        }

        // ------------------------------------------------------------------ chargement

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
            ConveyorItem carton = null;
            for (float t = 0f; t < _waitCartonTimeout && carton == null; t += Time.deltaTime)
            {
                if (!Walker.IsDown)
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
                for (float t = 0f; t < 60f && (slot.Occupant == null || slot.Occupant.IsFull || slot.Occupant.Carrier != null); t += Time.deltaTime) yield return null;
                var shelf = slot.Occupant;
                if (shelf != null && !shelf.IsFull && shelf.Carrier == null)
                {
                    yield return Face(shelf.transform.position);
                    shelf.InUse = true;
                    yield return new WaitForSeconds(_handlingTime);
                    Holding = null;
                    shelf.TryStore(carton);
                    shelf.InUse = false;
                    CartonsLoaded++;
                }
                else
                {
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

        // ------------------------------------------------------------------ expédition

        public bool StartShipping(ShippingRequest req, Action<OperatorZone> done)
        {
            if (Busy) return false;
            Busy = true; CurrentTask = "Expédition " + req.Type;
            StartCoroutine(Shipping(req, done));
            return true;
        }

        private IEnumerator Shipping(ShippingRequest req, Action<OperatorZone> done)
        {
            var slot = req.Slot;
            var stand = slot.OperatorPoint != null ? slot.OperatorPoint.position : slot.transform.position;
            yield return WalkTo(stand);
            for (float t = 0f; t < 240f && (slot.Occupant == null || slot.Occupant.Carrier != null); t += Time.deltaTime)
            {
                ShippingWaitTime += Time.deltaTime;
                yield return null;
            }
            var shelf = slot.Occupant;
            if (shelf == null || shelf != req.Shelf || shelf.Carrier != null || shelf.Slot != slot)
            {
                // L'étagère peut encore être en route après le délai d'attente.
                // Libérer l'opérateur, conserver la demande et permettre une nouvelle prise.
                req.TimeoutRetries++;
                req.ClaimedBy = null;
                EndTask();
                done?.Invoke(this);
                yield break;
            }
            if (shelf != null)
            {
                req.MatchedShelf = shelf == req.Shelf;
                req.TreatmentStartedAt = Time.time;
                yield return Face(shelf.transform.position);
                SetWorking(true);
                shelf.InUse = true;
                yield return new WaitForSeconds(_handlingTime * 2f);
                var carton = shelf.TakeCarton(req.Type);
                shelf.InUse = false;
                if (carton != null)
                {
                    Grab(carton);
                    var table = req.Counter != null ? req.Counter.TableTop : null;
                    if (table != null) yield return Face(table.position);
                    yield return new WaitForSeconds(_handlingTime);
                    Holding = null;
                    if (table != null) { carton.transform.SetParent(table, true); carton.transform.position = table.position + Vector3.up * 0.02f; }
                    Destroy(carton.gameObject, 4f);   // le carton part chez le client
                    CartonsShipped++;
                    if (req.Counter != null) req.Counter.CartonsShipped++;
                    req.Picked = true;
                }
            }
            req.CompletedAt = Time.time;
            req.Done = true;
            EndTask();
            done?.Invoke(this);
        }
    }
}
