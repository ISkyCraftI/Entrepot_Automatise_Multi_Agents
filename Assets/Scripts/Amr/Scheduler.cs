using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Entrepot.Convoyage;
using Entrepot.Humains;
using Entrepot.Modele;
using Entrepot.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Entrepot.Amr
{
    /// <summary>Demande de prélèvement au comptoir de rendu : l'étagère est (ou sera) sur <see cref="Slot"/>.</summary>
    public sealed class ShippingRequest
    {
        public ShelfSlot Slot;
        public Shelf Shelf;
        public ReturnCounter Counter;
        public ProductType Type;
        public OperatorZone ClaimedBy;
        public bool Done, Picked;
        public float CreatedAt, ArrivedAt = -1f, TreatmentStartedAt = -1f, CompletedAt = -1f;
        public bool MatchedShelf;
        public int TimeoutRetries;
    }

    [Serializable]
    public sealed class ShippingTiming
    {
        public float CreatedAt, ArrivedAt, TreatmentStartedAt, CompletedAt;
        public bool Picked, MatchedShelf;
        public int TimeoutRetries;
    }

    /// <summary>
    /// Ordonnanceur de la zone robots (diagramme : Scheduler).
    /// <list type="bullet">
    /// <item>Robots : une étagère vide va sur chaque emplacement de chargement libre ; une étagère pleine part au stockage.</item>
    /// <item>Humains : modèle « pull ». Un opérateur libre demande une tâche (<see cref="TryClaim"/>) pour son rôle
    /// principal, puis secondaire.</item>
    /// <item>Commandes (« THREAD HANDLES ORDER ») : une coroutine par comptoir de rendu. Pour chaque produit, un robot
    /// amène une étagère qui le contient devant le comptoir, un opérateur prend le carton, puis un robot ramène l'étagère.</item>
    /// </list>
    /// Les API de Unity ne sont utilisables que sur le thread principal : les « threads » sont des coroutines.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Scheduler : MonoBehaviour
    {
        public static Scheduler Instance { get; private set; }

        [SerializeField] private ConveyorLine _carousel;
        [Header("Commandes")]
        [SerializeField] private float _orderInterval = 25f;
        [SerializeField] private int _maxPendingOrders = 8;
        [SerializeField] private Vector2Int _productsPerOrder = new Vector2Int(1, 2);
        [SerializeField] private int _seed = 5;
        [SerializeField] private bool _showPanel = true;

        /// <summary>File des commandes (diagramme : Scheduler.orders).</summary>
        public List<Order> orders = new List<Order>();

        public int OrdersDone { get; private set; }
        public int OrdersCreated => _nextOrderId - 1;

        [Header("Stratégies")]
        public RangementStrategy Rangement = RangementStrategy.PlusRemplieDAbord;
        public ExpeditionStrategy Expedition = ExpeditionStrategy.UnCartonParProduit;
        public RobotStrategy RobotChoice = RobotStrategy.PlusProche;
        public bool JointShippingChoice { get; private set; }
        public bool OperatorsAfterArrival { get; private set; }
        public int ShippingClaims { get; private set; }
        public int ShippingClaimsBeforeArrival { get; private set; }
        public int JointDecisions { get; private set; }
        public int JointPairsEvaluated { get; private set; }
        public int JointShelfChanges { get; private set; }
        public readonly List<ShippingTiming> ShippingHistory = new List<ShippingTiming>();

        // Diagnostic de la variante ; compteurs depuis le début de l'essai.
        public int PathDecisions { get; private set; }
        public int PathRankChanges { get; private set; }
        public int PathQueries { get; private set; }
        public int PathUnreachableCandidates { get; private set; }
        public int DispatchAssignments { get; private set; }

        public IReadOnlyList<Turtle> Robots => _robots;
        public IReadOnlyList<OperatorZone> Operators => _operators;
        public IReadOnlyList<ReturnCounter> Counters => _counters;
        public IReadOnlyList<Shelf> Shelves => _shelves;
        public IReadOnlyList<ShippingRequest> ActiveShippingRequests => _requests;
        public bool ShowPanel { get => _showPanel; set => _showPanel = value; }

        /// <summary>Applique une configuration de simulation (appelé par le générateur de site, avant Start).</summary>
        public void Configure(SimConfig c, bool maxThroughput)
        {
            _productsPerOrder = new Vector2Int(c.produitsParCommandeMin, c.produitsParCommandeMax);
            _seed = c.seed;
            _uncappedDemand = c.demandeNonPlafonnee;
            JointShippingChoice = c.choixConjointExpedition;
            OperatorsAfterArrival = c.operateursApresArrivee;
            Rangement = c.rangement; Expedition = c.expedition; RobotChoice = c.choixRobot;
            int places = c.nbComptoirs * c.nbEtageresParComptoir;
            // Débit maximal : la demande n'est jamais le facteur limitant (file de commandes toujours pleine).
            _orderInterval = maxThroughput ? 1f : c.IntervalleCommandes;
            _maxPendingOrders = maxThroughput ? places * 2 + 2 : Mathf.Max(8, places * 2);
        }

        private readonly HashSet<Shelf> _parked = new HashSet<Shelf>();
        private readonly Dictionary<Shelf, float> _parkTime = new Dictionary<Shelf, float>();
        private bool _uncappedDemand;
        private bool Lot => Expedition == ExpeditionStrategy.LotParEtagere;
        public float AverageLeadTime { get; private set; }
        public ConveyorLine Carousel { get => _carousel; set => _carousel = value; }

        private Turtle[] _robots = Array.Empty<Turtle>();
        private OperatorZone[] _operators = Array.Empty<OperatorZone>();
        private ShelfSlot[] _slots = Array.Empty<ShelfSlot>();
        private Shelf[] _shelves = Array.Empty<Shelf>();
        private ReturnCounter[] _counters = Array.Empty<ReturnCounter>();
        private readonly List<ShippingRequest> _requests = new List<ShippingRequest>();
        private System.Random _rng;
        private int _nextOrderId = 1;
        private float _dispatchTimer;
        private int _loadingInProgress;

        private void Awake() => Instance = this;

        private void Start()
        {
            _rng = new System.Random(_seed);
            _robots = FindObjectsByType<Turtle>().OrderBy(x => x.name, StringComparer.Ordinal).ToArray();
            _operators = FindObjectsByType<OperatorZone>().OrderBy(x => x.name, StringComparer.Ordinal).ToArray();
            _slots = FindObjectsByType<ShelfSlot>().OrderBy(x => x.name, StringComparer.Ordinal).ToArray();
            _shelves = FindObjectsByType<Shelf>().OrderBy(x => x.name, StringComparer.Ordinal).ToArray();
            _counters = FindObjectsByType<ReturnCounter>().OrderBy(x => x.name, StringComparer.Ordinal).ToArray();
            // Une étagère sans emplacement prend l'emplacement libre le plus proche (à 0,8 m près).
            foreach (var sh in _shelves.Where(s => s.Slot == null))
            {
                var best = _slots.Where(sl => sl.Occupant == null).OrderBy(sl => Flat(sl.transform.position - sh.transform.position).sqrMagnitude).FirstOrDefault();
                if (best != null && Flat(best.transform.position - sh.transform.position).magnitude < 0.8f) { best.Occupant = sh; sh.Slot = best; }
            }
            StartCoroutine(GenerateOrders());
            foreach (var c in _counters) StartCoroutine(CounterLoop(c));
            if (Lot) StartCoroutine(ParkingLoop());
        }

        private static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

        // ------------------------------------------------------------------ robots : chargement / stockage

        private void Update()
        {
            if (Keyboard.current != null && Keyboard.current.sKey.wasPressedThisFrame) Turtle.SafetyEnabled = !Turtle.SafetyEnabled;
            if (Keyboard.current != null && Keyboard.current.pKey.wasPressedThisFrame) _showPanel = !_showPanel;
            _dispatchTimer -= Time.deltaTime;
            if (_dispatchTimer > 0f) return;
            _dispatchTimer = 0.5f;

            foreach (var slot in _slots)
            {
                if (slot.Kind != ShelfSlot.SlotKind.Chargement) continue;
                var occ = slot.Occupant;
                if (occ == null && !slot.Reserved)
                {
                    var empty = Nearest(_shelves.Where(s => s.IsAvailable && s.IsEmpty && s.Slot != null && s.Slot.Kind == ShelfSlot.SlotKind.Stockage), slot.transform.position);
                    if (empty != null) AssignRobot(empty, slot);
                }
                else if (occ != null && occ.IsFull && occ.IsAvailable && !slot.Staffed)
                {
                    var dest = Nearest(_slots.Where(s => s.Kind == ShelfSlot.SlotKind.Stockage && s.IsFree), slot.transform.position);
                    if (dest != null) AssignRobot(occ, dest);
                }
            }
        }

        private bool AssignRobot(Shelf shelf, ShelfSlot dest, Action<Turtle> done = null)
        {
            var available = _robots.Where(r => r.IsAvailable);
            if (RobotChoice == RobotStrategy.TrajetNavMesh)
            {
                // Ne changer que le classement des robots. Réservations, destination et
                // contrôle d'énergie restent identiques aux autres stratégies.
                var candidates = available.Select(r => new
                    {
                        Robot = r,
                        Seconds = r.EstimatedPickupSeconds(shelf),
                        DirectDistance = Flat(r.transform.position - shelf.transform.position).sqrMagnitude
                    })
                    .OrderBy(x => x.Seconds).ThenBy(x => x.DirectDistance).ToArray();
                if (candidates.Length == 0) return false;
                PathDecisions++;
                PathQueries += candidates.Length;
                PathUnreachableCandidates += candidates.Count(x => float.IsPositiveInfinity(x.Seconds));
                // Différence du premier choix, avant les éventuels refus d'énergie.
                if (candidates[0].Robot != candidates.OrderBy(x => x.DirectDistance).First().Robot)
                    PathRankChanges++;
                foreach (var candidate in candidates)
                    if (!float.IsPositiveInfinity(candidate.Seconds) && candidate.Robot.Assign(shelf, dest, done))
                    { DispatchAssignments++; return true; }
                return false;
            }
            var ordered = RobotChoice == RobotStrategy.MeilleureBatterie
                ? available.OrderByDescending(r => Mathf.Round(r.batterie / 10f))
                           .ThenBy(r => Flat(r.transform.position - shelf.transform.position).sqrMagnitude)
                : available.OrderBy(r => Flat(r.transform.position - shelf.transform.position).sqrMagnitude);
            // Si le plus proche manque d'énergie pour cette mission, essayer les autres.
            foreach (var robot in ordered) if (robot.Assign(shelf, dest, done))
                { DispatchAssignments++; return true; }
            return false;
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

        /// <summary>Choix de la paire, pour le même emplacement d'expédition déjà choisi.</summary>
        private bool AssignShippingPair(ProductType type, ShelfSlot destination, Action<Turtle> done, out Shelf chosen)
        {
            chosen = null;
            var shelves = _shelves.Where(s => s.IsAvailable && s.Slot != null &&
                s.Slot.Kind == ShelfSlot.SlotKind.Stockage && s.Contains(type)).ToArray();
            var robots = _robots.Where(r => r.IsAvailable).ToArray();
            if (shelves.Length == 0 || robots.Length == 0) return false;
            var previous = Nearest(shelves, destination.transform.position);
            var pairs = (from shelf in shelves from robot in robots select new
                { Shelf = shelf, Robot = robot, Seconds = robot.EstimatedMissionSeconds(shelf, destination) })
                .OrderBy(x => x.Seconds).ThenBy(x => x.Shelf.name, StringComparer.Ordinal)
                .ThenBy(x => x.Robot.name, StringComparer.Ordinal).ToArray();
            JointDecisions++;
            JointPairsEvaluated += pairs.Length;
            foreach (var pair in pairs)
            {
                if (float.IsPositiveInfinity(pair.Seconds) || !pair.Robot.Assign(pair.Shelf, destination, done)) continue;
                chosen = pair.Shelf;
                DispatchAssignments++;
                if (chosen != previous) JointShelfChanges++;
                return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ humains : tâches à la demande

        /// <summary>Un opérateur libre demande une tâche pour <paramref name="role"/>. true = une tâche a démarré.</summary>
        public bool TryClaim(HumanRole role, OperatorZone op)
        {
            switch (role)
            {
                case HumanRole.Chargement:
                {
                    if (_carousel == null || _carousel.Count <= _loadingInProgress) return false;
                    var free = _slots.Where(s => s.Kind == ShelfSlot.SlotKind.Chargement && !s.Staffed && s.Occupant != null
                                                 && !s.Occupant.IsFull && s.Occupant.Carrier == null && !s.Occupant.Reserved);
                    float Dist(ShelfSlot s) => Flat(s.transform.position - op.transform.position).sqrMagnitude;
                    ShelfSlot slot;
                    switch (Rangement)
                    {
                        case RangementStrategy.PlusProche:   // le moins de marche
                            slot = free.OrderBy(Dist).FirstOrDefault(); break;
                        case RangementStrategy.Equilibre:    // toutes les étagères se remplissent au même rythme
                            slot = free.OrderBy(s => s.Occupant.CartonCount).ThenBy(Dist).FirstOrDefault(); break;
                        default:                             // la plus avancée d'abord : elle part plus vite au stockage
                            slot = free.OrderByDescending(s => s.Occupant.CartonCount).ThenBy(Dist).FirstOrDefault(); break;
                    }
                    if (slot == null) return false;
                    slot.Staffed = true;
                    _loadingInProgress++;
                    if (op.StartLoading(slot, _carousel, _ => _loadingInProgress--)) return true;
                    slot.Staffed = false; _loadingInProgress--;
                    return false;
                }
                case HumanRole.Expedition:
                {
                    ShippingRequest best = null; float bd = float.MaxValue;
                    foreach (var r in _requests)
                    {
                        if (r.Done || r.ClaimedBy != null) continue;
                        if (OperatorsAfterArrival && !ShippingReady(r)) continue;
                        float d = Flat(r.Slot.transform.position - op.transform.position).sqrMagnitude;
                        if (d < bd) { bd = d; best = r; }
                    }
                    if (best == null) return false;
                    best.ClaimedBy = op;
                    bool beforeArrival = !ShippingReady(best);
                    if (op.StartShipping(best, null))
                    {
                        ShippingClaims++;
                        if (beforeArrival) ShippingClaimsBeforeArrival++;
                        return true;
                    }
                    best.ClaimedBy = null;
                    return false;
                }
            }
            return false;
        }

        private static bool ShippingReady(ShippingRequest request) =>
            request.Shelf != null && request.Slot != null && request.Slot.Occupant == request.Shelf &&
            request.Shelf.Carrier == null && request.Shelf.Slot == request.Slot;

        // ------------------------------------------------------------------ commandes

        private IEnumerator GenerateOrders()
        {
            var types = (ProductType[])Enum.GetValues(typeof(ProductType));
            float nextArrival = _orderInterval;
            while (true)
            {
                if (_uncappedDemand)
                {
                    // Horaires absolus depuis le chargement : pas de dérive des WaitForSeconds.
                    while (Time.timeSinceLevelLoad < nextArrival) yield return null;
                    nextArrival += _orderInterval;
                }
                else yield return new WaitForSeconds(_orderInterval);
                if (!_uncappedDemand && orders.Count(o => o.State != OrderState.Terminee) >= _maxPendingOrders) continue;
                var order = new Order { Id = _nextOrderId++, CreatedAt = Time.time };
                int n = _rng.Next(_productsPerOrder.x, _productsPerOrder.y + 1);
                for (int i = 0; i < n; i++) order.OrderedProducts.Add(new Product(types[_rng.Next(types.Length)], 0));
                orders.Add(order);
            }
        }

        /// <summary>« THREAD HANDLES ORDER() » : un comptoir traite ses commandes l'une après l'autre.</summary>
        private IEnumerator CounterLoop(ReturnCounter counter)
        {
            while (true)
            {
                // En mode « lot », on sert d'abord les commandes que les étagères déjà au comptoir peuvent satisfaire.
                var order = orders.Where(o => o.State == OrderState.EnAttente && CanServe(o, counter))
                                  .OrderByDescending(o => Lot ? o.OrderedProducts.Count(p => ParkedWith(counter, p.Type) != null) : 0)
                                  .FirstOrDefault();
                if (order == null) { counter.Status = "libre"; yield return new WaitForSeconds(1f); continue; }
                order.State = OrderState.EnCours;
                counter.Status = "commande " + order.Id;
                int running = order.OrderedProducts.Count;
                foreach (var product in order.OrderedProducts) StartCoroutine(ServeProduct(counter, product, () => running--));
                while (running > 0) yield return null;
                order.State = OrderState.Terminee;
                order.CompletedAt = Time.time;
                OrdersDone++;
                counter.OrdersDone++;
                AverageLeadTime += ((order.CompletedAt - order.CreatedAt) - AverageLeadTime) / OrdersDone;
            }
        }

        private IEnumerator ServeProduct(ReturnCounter counter, Product product, Action done)
        {
            // Une tentative de service n'est pas une livraison. La commande reste
            // en cours jusqu'au prélèvement effectif de chaque produit.
            while (product.Sku != -1) yield return ServeProductAttempt(counter, product);
            done();
        }

        private IEnumerator ServeProductAttempt(ReturnCounter counter, Product product)
        {
            // 1) un robot amène devant le comptoir une étagère qui contient le produit
            Shelf shelf = null; ShelfSlot slot = null;
            ShippingRequest req = null;
            float arrivedAt = -1f;
            Action<Turtle> arrived = _ => { arrivedAt = Time.time; if (req != null) req.ArrivedAt = arrivedAt; };
            while (true)
            {
                if (Lot && (shelf = ParkedWith(counter, product.Type)) != null) { slot = shelf.Slot; _parkTime[shelf] = Time.time; arrivedAt = Time.time; break; }
                slot = counter.Slots.FirstOrDefault(s => s.IsFree);
                if (JointShippingChoice)
                {
                    if (slot != null && AssignShippingPair(product.Type, slot, arrived, out shelf)) break;
                }
                else
                {
                    shelf = slot == null ? null : Nearest(_shelves.Where(s => s.IsAvailable && s.Slot != null && s.Slot.Kind == ShelfSlot.SlotKind.Stockage && s.Contains(product.Type)), slot.transform.position);
                    if (slot != null && shelf != null && AssignRobot(shelf, slot, arrived)) break;
                }
                yield return new WaitForSeconds(1f);
            }
            // 2) un opérateur (rôle expédition) prend le carton — il peut partir avant l'arrivée du robot
            req = new ShippingRequest { Slot = slot, Shelf = shelf, Counter = counter, Type = product.Type, CreatedAt = Time.time, ArrivedAt = arrivedAt };
            _requests.Add(req);
            while (!req.Done) yield return null;
            _requests.Remove(req);
            ShippingHistory.Add(new ShippingTiming { CreatedAt = req.CreatedAt, ArrivedAt = req.ArrivedAt,
                TreatmentStartedAt = req.TreatmentStartedAt, CompletedAt = req.CompletedAt, Picked = req.Picked, MatchedShelf = req.MatchedShelf, TimeoutRetries = req.TimeoutRetries });
            if (req.Picked) product.Sku = -1;
            // 3) un robot ramène l'étagère au stockage. En mode « lot », elle reste au comptoir si elle sert encore.
            if (Lot && shelf.Slot == slot)
            {
                if (_requests.Any(r => r.Shelf == shelf && !r.Done)) { yield break; }   // un autre produit l'utilise
                if (Useful(shelf)) { _parked.Add(shelf); _parkTime[shelf] = Time.time; yield break; }
            }
            _parked.Remove(shelf);
            while (shelf.Slot == slot)
            {
                if (shelf.IsAvailable)
                {
                    var dest = Nearest(_slots.Where(s => s.Kind == ShelfSlot.SlotKind.Stockage && s.IsFree), slot.transform.position);
                    if (dest != null && AssignRobot(shelf, dest)) break;
                }
                yield return new WaitForSeconds(1f);
            }
        }

        private bool CanServe(Order o, ReturnCounter counter) =>
            o.OrderedProducts.All(p => (Lot && ParkedWith(counter, p.Type) != null) ||
                                       _shelves.Any(s => s.IsAvailable && s.Slot != null && s.Slot.Kind == ShelfSlot.SlotKind.Stockage && s.Contains(p.Type)));

        /// <summary>Étagère garée devant ce comptoir qui a encore un carton libre du type demandé.</summary>
        private Shelf ParkedWith(ReturnCounter counter, ProductType type)
        {
            foreach (var s in counter.Slots)
            {
                var sh = s.Occupant;
                if (sh == null || !_parked.Contains(sh) || sh.Carrier != null || sh.Reserved || sh.Slot != s) continue;
                int taken = _requests.Count(r => r.Shelf == sh && !r.Done && r.Type == type);
                if (sh.CountCartons(type) > taken) return sh;
            }
            return null;
        }

        /// <summary>Une commande en attente a besoin d'un produit que l'étagère contient.</summary>
        private bool Useful(Shelf sh) =>
            !sh.IsEmpty && orders.Any(o => o.State == OrderState.EnAttente && o.OrderedProducts.Any(p => sh.Contains(p.Type)));

        /// <summary>Mode « lot » : renvoie au stockage les étagères garées qui ne servent plus, ou qui bloquent le comptoir trop longtemps.</summary>
        private IEnumerator ParkingLoop()
        {
            var wait = new WaitForSeconds(2f);
            while (true)
            {
                yield return wait;
                foreach (var sh in _parked.ToList())
                {
                    if (sh.Slot == null || sh.Slot.Kind != ShelfSlot.SlotKind.Expedition) { _parked.Remove(sh); continue; }
                    if (_requests.Any(r => r.Shelf == sh && !r.Done)) { _parkTime[sh] = Time.time; continue; }
                    float idle = Time.time - _parkTime[sh];
                    bool counterFull = !sh.Slot.Counter.Slots.Any(s => s.IsFree);
                    if (Useful(sh) && idle < 40f && !(counterFull && idle > 8f)) continue;
                    if (!sh.IsAvailable) continue;
                    var dest = Nearest(_slots.Where(s => s.Kind == ShelfSlot.SlotKind.Stockage && s.IsFree), sh.transform.position);
                    if (dest != null && AssignRobot(sh, dest)) _parked.Remove(sh);
                }
            }
        }

        // ------------------------------------------------------------------ panneau de suivi (P : afficher/masquer, S : sécurité)

        private void OnGUI()
        {
            if (!_showPanel) return;
            var rich = new GUIStyle(GUI.skin.label) { richText = true, fontSize = 11, margin = new RectOffset(2, 2, 0, 0), padding = new RectOffset(2, 2, 0, 0) };
            GUILayout.BeginArea(new Rect(8, 40, 400, Screen.height - 48));
            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.Label($"<b>Sécurité robots</b> : {(Turtle.SafetyEnabled ? "<color=lime>ACTIVE</color>" : "<color=red>DÉSACTIVÉE</color>")} (S)    panneau (P)", rich);
            GUILayout.Label($"<b>Accidents</b> : {AccidentRegistry.Total}   gravité totale {AccidentRegistry.GravityTotal}   max {AccidentRegistry.GravityMax}/10", rich);
            foreach (var a in AccidentRegistry.Log.Skip(Math.Max(0, AccidentRegistry.Total - 3))) GUILayout.Label("   " + a, rich);
            GUILayout.Label($"<b>Commandes</b> : {OrdersDone} terminées (délai moyen {AverageLeadTime:F0} s), {orders.Count(o => o.State == OrderState.EnAttente)} en attente", rich);
            GUILayout.Label("   " + string.Join("   ", _counters.Select(c => $"{c.name} : {c.Status}")), rich);
            GUILayout.Label($"<b>Carrousel</b> : {(_carousel != null ? _carousel.Count : 0)} cartons   <b>Stockage</b> : {_shelves.Count(s => s.Slot != null && s.Slot.Kind == ShelfSlot.SlotKind.Stockage && !s.IsEmpty)} étagères avec cartons", rich);
            GUILayout.Label("<b>Robots</b>", rich);
            foreach (var r in _robots) GUILayout.Label($"   {r.name} : {r.CurrentState}{(r.YieldingToHuman ? " <color=orange>(cède)</color>" : "")}  {r.batterie:F0} %", rich);
            GUILayout.Label("<b>Humains</b> [principal / secondaire]", rich);
            foreach (var op in _operators)
            {
                var h = op.GetComponent<HumanAgent>();
                string state = h != null && h.IsDown ? "<color=red>À TERRE</color>" : op.Busy ? op.CurrentTask + (op.OnSecondaryRole ? " (2nd)" : "") : "aléatoire";
                GUILayout.Label($"   {op.name} [{Short(op.PrimaryRole)}/{Short(op.SecondaryRole)}] : {state}", rich);
            }
            GUILayout.EndVertical();
            GUILayout.EndArea();
        }

        private static string Short(HumanRole r) => r == HumanRole.Chargement ? "Charg." : "Expé.";
    }
}
