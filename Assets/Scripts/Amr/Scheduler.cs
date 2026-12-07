using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Entrepot.Convoyage;
using Entrepot.Modele;
using UnityEngine;

namespace Entrepot.Amr
{
    /// <summary>
    /// Ordonnanceur de la zone robots (diagramme : Scheduler).
    /// <list type="bullet">
    /// <item>Chargement : un emplacement de chargement vide reçoit une étagère vide (robot) ; un opérateur y range
    /// les cartons du carrousel ; une étagère pleine part au stockage (robot).</item>
    /// <item>Commandes (« THREAD HANDLES ORDER ») : une coroutine traite la file des commandes une par une.
    /// Pour chaque produit, un robot amène au poste d'expédition une étagère qui le contient, un opérateur prend
    /// le carton, puis un robot ramène l'étagère au stockage.</item>
    /// </list>
    /// Les API de Unity ne sont utilisables que sur le thread principal : la « thread » est une coroutine.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Scheduler : MonoBehaviour
    {
        [SerializeField] private ConveyorLine _carousel;
        [SerializeField] private ShelfSlot _expedition;
        [SerializeField] private Transform _expeditionTable;
        [Header("Commandes")]
        [SerializeField] private float _orderInterval = 25f;
        [SerializeField] private int _maxPendingOrders = 6;
        [SerializeField] private Vector2Int _productsPerOrder = new Vector2Int(1, 2);
        [SerializeField] private int _seed = 5;
        [SerializeField] private bool _showPanel = true;

        /// <summary>File des commandes (diagramme : Scheduler.orders).</summary>
        public List<Order> orders = new List<Order>();

        public int OrdersDone { get; private set; }
        public float AverageLeadTime { get; private set; }

        private Turtle[] _robots;
        private OperatorZone[] _operators;
        private ShelfSlot[] _slots;
        private Shelf[] _shelves;
        private System.Random _rng;
        private int _nextOrderId = 1;
        private float _dispatchTimer;

        private void Start()
        {
            _rng = new System.Random(_seed);
            _robots = FindObjectsByType<Turtle>();
            _operators = FindObjectsByType<OperatorZone>();
            _slots = FindObjectsByType<ShelfSlot>();
            _shelves = FindObjectsByType<Shelf>();
            // Chaque étagère occupe l'emplacement le plus proche (à 0,8 m près).
            foreach (var sh in _shelves)
            {
                ShelfSlot best = null; float bd = 0.8f;
                foreach (var sl in _slots)
                {
                    if (sl.Occupant != null) continue;
                    float d = Flat(sl.transform.position - sh.transform.position).magnitude;
                    if (d < bd) { bd = d; best = sl; }
                }
                if (best != null) { best.Occupant = sh; sh.Slot = best; }
            }
            StartCoroutine(GenerateOrders());
            StartCoroutine(HandleOrders());
        }

        private static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

        // ------------------------------------------------------------------ chargement

        private void Update()
        {
            _dispatchTimer -= Time.deltaTime;
            if (_dispatchTimer > 0f) return;
            _dispatchTimer = 0.5f;

            foreach (var slot in _slots)
            {
                if (slot.Kind != ShelfSlot.SlotKind.Chargement) continue;
                var occ = slot.Occupant;
                if (occ == null && !slot.Reserved)
                {
                    // Amener une étagère vide.
                    var empty = Nearest(_shelves.Where(s => s.IsAvailable && s.IsEmpty && s.Slot != null && s.Slot.Kind == ShelfSlot.SlotKind.Stockage), slot.transform.position);
                    if (empty != null) AssignRobot(empty, slot);
                }
                else if (occ != null && occ.IsFull && occ.IsAvailable && !slot.Staffed)
                {
                    // Ranger l'étagère pleine.
                    var dest = Nearest(_slots.Where(s => s.Kind == ShelfSlot.SlotKind.Stockage && s.IsFree), slot.transform.position);
                    if (dest != null) AssignRobot(occ, dest);
                }
                else if (occ != null && !occ.IsFull && occ.Carrier == null && !occ.Reserved && !slot.Staffed && _carousel != null && _carousel.Count > 0)
                {
                    var op = Nearest(_operators.Where(o => !o.Busy), slot.transform.position);
                    if (op != null && op.StartLoading(slot, _carousel, null)) slot.Staffed = true;
                }
            }
        }

        private bool AssignRobot(Shelf shelf, ShelfSlot dest, Action<Turtle> done = null)
        {
            var robot = Nearest(_robots.Where(r => r.IsAvailable), shelf.transform.position);
            return robot != null && robot.Assign(shelf, dest, done);
        }

        private static T Nearest<T>(IEnumerable<T> items, Vector3 p) where T : Component
        {
            T best = null; float bd = float.MaxValue;
            foreach (var it in items)
            {
                float d = Flat(it.transform.position - p).sqrMagnitude;
                if (d < bd) { bd = d; best = it; }
            }
            return best;
        }

        // ------------------------------------------------------------------ commandes

        private IEnumerator GenerateOrders()
        {
            var types = (ProductType[])Enum.GetValues(typeof(ProductType));
            while (true)
            {
                yield return new WaitForSeconds(_orderInterval);
                if (orders.Count(o => o.State != OrderState.Terminee) >= _maxPendingOrders) continue;
                var order = new Order { Id = _nextOrderId++, CreatedAt = Time.time };
                int n = _rng.Next(_productsPerOrder.x, _productsPerOrder.y + 1);
                for (int i = 0; i < n; i++) order.OrderedProducts.Add(new Product(types[_rng.Next(types.Length)], 0));
                orders.Add(order);
            }
        }

        /// <summary>« THREAD HANDLES ORDER() » : traite les commandes l'une après l'autre.</summary>
        private IEnumerator HandleOrders()
        {
            while (true)
            {
                var order = orders.FirstOrDefault(o => o.State == OrderState.EnAttente && CanServe(o));
                if (order == null || _expedition == null) { yield return new WaitForSeconds(1f); continue; }
                order.State = OrderState.EnCours;
                foreach (var product in order.OrderedProducts)
                {
                    // 1) un robot amène une étagère qui contient le produit au poste d'expédition
                    Shelf shelf = null;
                    while (shelf == null)
                    {
                        shelf = Nearest(_shelves.Where(s => s.IsAvailable && s.Slot != null && s.Slot.Kind == ShelfSlot.SlotKind.Stockage && s.Contains(product.Type)), _expedition.transform.position);
                        if (shelf == null || !_expedition.IsFree || !AssignRobot(shelf, _expedition)) { shelf = null; yield return new WaitForSeconds(1f); }
                    }
                    // 2) un opérateur prend le carton
                    bool picked = false, finished = false;
                    while (!finished)
                    {
                        var op = Nearest(_operators.Where(o => !o.Busy), _expedition.transform.position);
                        if (op != null && op.StartShipping(_expedition, product.Type, _expeditionTable, (o, ok) => { picked = ok; finished = true; })) break;
                        yield return new WaitForSeconds(1f);
                    }
                    while (!finished) yield return null;
                    // 3) un robot ramène l'étagère au stockage
                    var back = shelf;
                    while (back.Slot == _expedition)
                    {
                        if (back.IsAvailable)
                        {
                            var dest = Nearest(_slots.Where(s => s.Kind == ShelfSlot.SlotKind.Stockage && s.IsFree), _expedition.transform.position);
                            if (dest != null && AssignRobot(back, dest)) break;
                        }
                        yield return new WaitForSeconds(1f);
                    }
                    if (picked) product.Sku = -1;
                }
                order.State = OrderState.Terminee;
                order.CompletedAt = Time.time;
                OrdersDone++;
                AverageLeadTime += ((order.CompletedAt - order.CreatedAt) - AverageLeadTime) / OrdersDone;
            }
        }

        private bool CanServe(Order o) =>
            o.OrderedProducts.All(p => _shelves.Any(s => s.Slot != null && s.Slot.Kind == ShelfSlot.SlotKind.Stockage && s.Contains(p.Type)));

        // ------------------------------------------------------------------ panneau de suivi

        private void OnGUI()
        {
            if (!_showPanel || _robots == null) return;
            GUILayout.BeginArea(new Rect(10, 10, 360, 420), GUI.skin.box);
            GUILayout.Label($"<b>Scheduler</b>  commandes terminées : {OrdersDone}  (délai moyen {AverageLeadTime:F0} s)", Rich());
            foreach (var o in orders.Where(o => o.State != OrderState.Terminee).Take(6)) GUILayout.Label(o.ToString());
            GUILayout.Label($"Carrousel : {(_carousel != null ? _carousel.Count : 0)} cartons", Rich());
            foreach (var r in _robots) GUILayout.Label($"{r.name} : {r.CurrentState}  batterie {r.batterie:F0} %");
            foreach (var op in _operators) GUILayout.Label($"{op.name} : {(op.Busy ? op.CurrentTask : "aléatoire")}");
            int stocked = _shelves.Count(s => s.Slot != null && s.Slot.Kind == ShelfSlot.SlotKind.Stockage && !s.IsEmpty);
            GUILayout.Label($"Étagères avec cartons au stockage : {stocked}");
            GUILayout.EndArea();
        }

        private static GUIStyle Rich() => new GUIStyle(GUI.skin.label) { richText = true };
    }
}
