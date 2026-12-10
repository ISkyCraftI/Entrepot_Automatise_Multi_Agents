using System.Collections.Generic;
using System.Linq;
using Entrepot.Amr;
using Entrepot.Convoyage;
using Entrepot.Humains;
using Entrepot.Modele;
using Entrepot.Simulation;
using UnityEngine;
using UnityEngine.AI;

namespace Entrepot.Site
{
    /// <summary>
    /// Génère au lancement la zone robots à partir de paramètres : étagères, robots-tortues (et leurs chargeurs),
    /// humains (rôles principal / secondaire), emplacements de chargement le long du carrousel, stockage,
    /// comptoirs de rendu et emplacements devant chaque comptoir.
    /// S'exécute avant les autres scripts (Awake, ordre -100) : le Scheduler trouve tout en place dans son Start.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    [DisallowMultipleComponent]
    public sealed class SiteGenerator : MonoBehaviour
    {
        [Header("Configuration utilisée si la scène est lancée sans passer par le menu")]
        public SimConfig configParDefaut = new SimConfig();

        [Header("Chargement le long du carrousel")]
        [Min(0)] public int maxChargementParCote = 8;

        [Header("Comptoirs de rendu")]
        [Tooltip("Coin ouest de la rangée de comptoirs ; les tables sont à ce z, les étagères au sud.")]
        public Vector3 origineComptoirs = new Vector3(8f, 0f, 27.6f);

        [Header("Stockage")]
        public Vector3 origineStockage = new Vector3(13.0f, 0f, 12.4f);
        [Min(1)] public int rangeesStockage = 9;
        [Min(0)] public int placesStockageEnPlus = 6;

        [Header("Robots")]
        [Tooltip("Premier chargeur ; les suivants vont vers l'ouest.")]
        public Vector3 origineChargeurs = new Vector3(12.2f, 0f, 11.0f);
        public float pasChargeurs = 1.4f;

        [Header("Humains")]
        public Vector3 pointApparitionHumains = new Vector3(6f, 0f, 25f);

        [Header("Modèles")]
        public GameObject prefabEtagere;
        public GameObject prefabRobot;
        public GameObject prefabHumain;
        public Material materiauChargeur;
        public Material materiauTable;
        public ConveyorLine carrousel;

        /// <summary>Configuration effectivement appliquée (menu, optimisation ou valeurs par défaut).</summary>
        public SimConfig Config { get; private set; }
        public int LignesOuvertes { get; private set; }

        private Transform _root;
        private System.Random _rng;
        private readonly List<Turtle> _robots = new List<Turtle>();

        private const float ShelfDepth = 0.82f, LaneHalf = 0.37f;

        private void Awake()
        {
            Config = (SimSession.Config ?? configParDefaut).Copie().Valider();
            var c = Config;
            _rng = new System.Random(c.seed);
            AccidentRegistry.Reset();
            Turtle.SafetyEnabled = c.securiteRobots;

            _root = new GameObject("Genere").transform;
            _root.SetParent(transform, false);
            var slotsRoot = Child("Emplacements");

            // --- Emplacements de chargement (deux côtés du carrousel)
            var loading = new List<ShelfSlot>();
            if (carrousel != null)
            {
                carrousel.Build();
                var pts = Enumerable.Range(0, 64).Select(i => carrousel.PointAt(carrousel.Length * i / 64f)).ToList();
                float xMin = pts.Min(p => p.x), xMax = pts.Max(p => p.x), zMin = pts.Min(p => p.z), zMax = pts.Max(p => p.z);
                float usable = (zMax - zMin) - 0.4f;
                int n = Mathf.Clamp(Mathf.FloorToInt(usable / c.pasChargement) + 1, 0, maxChargementParCote);
                while (n > 0 && (n - 1) * c.pasChargement > usable) n--;
                float z0 = (zMin + zMax) / 2f - (n - 1) * c.pasChargement / 2f;
                for (int side = 0; side < 2; side++)
                {
                    bool west = side == 0;
                    float laneX = west ? xMin : xMax;
                    float edge = laneX + (west ? -LaneHalf : LaneHalf);
                    float shelfX = edge + (west ? -1 : 1) * (c.distanceEtagereTapis + ShelfDepth / 2f);
                    float standX = edge + (west ? -1 : 1) * (c.distanceEtagereTapis / 2f);
                    for (int i = 0; i < n; i++)
                    {
                        float z = z0 + i * c.pasChargement;
                        var s = Slot(slotsRoot, $"Chargement_{(west ? "O" : "E")}{i + 1}", new Vector3(shelfX, 0, z), west ? 90f : 270f, ShelfSlot.SlotKind.Chargement);
                        s.OperatorPoint = Point(s.transform, "Point_Operateur", new Vector3(standX, 0f, z));
                        s.PickPoint = Point(s.transform, "Point_Prise", new Vector3(laneX, carrousel.PointAt(0f).y, z));
                        loading.Add(s);
                    }
                }
            }

            // --- Répartition : étagères vides aux places de chargement, pré-remplies (« faites la veille ») au stockage
            int prefilled = c.etageresPreRemplies;
            int emptyShelves = c.nbEtageres - prefilled;
            int emptyAtLoading = Mathf.Min(emptyShelves, loading.Count);
            int inStorage = c.nbEtageres - emptyAtLoading;

            // --- Stockage : paires de colonnes séparées par une allée robots
            int storageNeeded = inStorage + placesStockageEnPlus + c.nbComptoirs * c.nbEtageresParComptoir;
            int perPair = rangeesStockage * 2;
            int pairs = Mathf.Max(1, Mathf.CeilToInt(storageNeeded / (float)perPair));
            var storage = new List<ShelfSlot>();
            for (int p = 0; p < pairs; p++)
                for (int col = 0; col < 2; col++)
                    for (int r = 0; r < rangeesStockage; r++)
                    {
                        var pos = origineStockage + new Vector3(p * 3.4f + col * 0.86f, 0f, r * 1.2f);
                        storage.Add(Slot(slotsRoot, $"Stockage_{p + 1}_{col + 1}_{r + 1}", pos, 90f, ShelfSlot.SlotKind.Stockage));
                    }

            // --- Comptoirs de rendu + emplacements devant
            var counters = Child("Comptoirs");
            float counterWidth = c.nbEtageresParComptoir * 1.35f;
            for (int k0 = 0; k0 < c.nbComptoirs; k0++)
            {
                float x0 = origineComptoirs.x + k0 * (counterWidth + 2.0f);
                var cg = new GameObject($"Comptoir_{k0 + 1}"); cg.transform.SetParent(counters, false);
                var rc = cg.AddComponent<ReturnCounter>();
                var table = GameObject.CreatePrimitive(PrimitiveType.Cube); table.name = "Table"; table.transform.SetParent(cg.transform, false);
                Destroy(table.GetComponent<Collider>());
                table.transform.position = new Vector3(x0 + counterWidth / 2f, 0.375f, origineComptoirs.z);
                table.transform.localScale = new Vector3(counterWidth, 0.75f, 0.6f);
                if (materiauTable != null) table.GetComponent<Renderer>().sharedMaterial = materiauTable;
                var obs = table.AddComponent<NavMeshObstacle>(); obs.carving = true; obs.shape = NavMeshObstacleShape.Box;
                rc.TableTop = Point(cg.transform, "Dessus_Table", new Vector3(x0 + counterWidth / 2f, 0.76f, origineComptoirs.z));
                for (int k = 0; k < c.nbEtageresParComptoir; k++)
                {
                    float x = x0 + 1.35f * (k + 0.5f);
                    var s = Slot(slotsRoot, $"Rendu_{k0 + 1}_{k + 1}", new Vector3(x, 0, origineComptoirs.z - 2.3f), 0f, ShelfSlot.SlotKind.Expedition);
                    s.Counter = rc;
                    s.OperatorPoint = Point(s.transform, "Point_Operateur", new Vector3(x, 0f, origineComptoirs.z - 0.95f));
                    rc.Slots.Add(s);
                }
            }

            // --- Étagères
            var shelvesRoot = Child("Etageres");
            var targets = loading.Take(emptyAtLoading).Concat(storage.Take(inStorage)).ToList();
            var network = FindAnyObjectByType<ConveyorNetwork>();
            var cartonPrefab = network != null ? network.CartonPrefab : null;
            var types = (ProductType[])System.Enum.GetValues(typeof(ProductType));
            int cartonsMade = 0;
            for (int i = 0; i < targets.Count; i++)
            {
                var sl = targets[i];
                var go = Instantiate(prefabEtagere, sl.transform.position, sl.transform.rotation, shelvesRoot);
                go.name = $"Etagere_{i + 1:00}";
                var sh = go.GetComponent<Shelf>();
                sl.Occupant = sh; sh.Slot = sl;
                // Les dernières étagères du stockage sont pleines dès le départ.
                bool full = i >= targets.Count - prefilled;
                if (!full || cartonPrefab == null) continue;
                go.name += "_Pleine";
                for (int k = 0; k < sh.Capacity; k++)
                {
                    var cg = Instantiate(cartonPrefab, sh.transform.position, cartonPrefab.transform.rotation);
                    cg.name = $"Carton_Veille_{++cartonsMade}";
                    var it = ConveyorItem.Attach(cg, ConveyorItem.ItemKind.Carton);
                    // Un carton préparé la veille contient des articles d'un même type (rangement par famille).
                    var t = types[_rng.Next(types.Length)];
                    for (int a = 0; a < c.articlesParCarton; a++) it.Products.Add(new Product(t, _rng.Next(1, 600)));
                    it.Contents = it.Products.Count;
                    if (!sh.TryStore(it)) { Destroy(cg); break; }
                }
            }

            // --- Robots et chargeurs
            var robotsRoot = Child("Robots");
            for (int i = 0; i < c.nbRobots; i++)
            {
                var p = origineChargeurs + Vector3.left * (pasChargeurs * i);
                var ch = GameObject.CreatePrimitive(PrimitiveType.Cube); ch.name = $"Chargeur_{i + 1}"; ch.transform.SetParent(robotsRoot, false);
                Destroy(ch.GetComponent<Collider>());
                ch.transform.position = p + Vector3.up * 0.005f; ch.transform.localScale = new Vector3(0.95f, 0.01f, 0.95f);
                if (materiauChargeur != null) ch.GetComponent<Renderer>().sharedMaterial = materiauChargeur;
                var r = Instantiate(prefabRobot, Snap(p, prefabRobot.GetComponent<NavMeshAgent>().agentTypeID), Quaternion.identity, robotsRoot);
                r.name = $"Tortue_{i + 1}";
                var t = r.GetComponent<Turtle>();
                if (t != null) { t.ChainJobs = c.enchainerMissions; t.ChargeReleaseLevel = c.repriseApresCharge; t.ReplanWhenStalled = c.recalculTrajetSiBloque; t.TrafficPolicy = c.circulation; t.Speed = c.vitesseRobots; t.ConsumptionPerMeter = c.consoBatterieParMetre; _robots.Add(t); }
            }

            // --- Humains de la zone robots : préparateurs d'étagères puis préparateurs de commandes
            var humansRoot = Child("Humains");
            int nZone = c.preparateursEtageres + c.preparateursCommandes;
            for (int i = 0; i < nZone; i++)
            {
                bool loader = i < c.preparateursEtageres;
                var p = pointApparitionHumains + new Vector3((float)_rng.NextDouble() * 5f - 2.5f, 0f, (float)_rng.NextDouble() * 3f - 1.5f);
                var h = Instantiate(prefabHumain, Snap(p, prefabHumain.GetComponent<NavMeshAgent>().agentTypeID), Quaternion.Euler(0, (float)_rng.NextDouble() * 360f, 0), humansRoot);
                h.name = loader ? $"Prep_Etageres_{i + 1:00}" : $"Prep_Commandes_{i - c.preparateursEtageres + 1:00}";
                var op = h.GetComponent<OperatorZone>();
                var primary = loader ? HumanRole.Chargement : HumanRole.Expedition;
                var other = loader ? HumanRole.Expedition : HumanRole.Chargement;
                op.PrimaryRole = primary;
                op.SecondaryRole = c.polyvalence ? other : primary;   // sans polyvalence : un seul rôle
                var ag = h.GetComponent<NavMeshAgent>();
                if (ag != null) ag.speed = c.vitesseHumains;
            }

            var sch = GetComponent<Scheduler>();
            if (sch != null)
            {
                if (sch.Carousel == null) sch.Carousel = carrousel;
                sch.Configure(c, SimSession.Objectif == Objectif.DebitMaximal && SimSession.Mode == SimMode.Optimisation);
                sch.ShowPanel = SimSession.Mode == SimMode.Manuel;
            }
            if (GetComponent<SimStats>() == null) gameObject.AddComponent<SimStats>();
            if (GetComponent<SimHud>() == null) gameObject.AddComponent<SimHud>();

            Debug.Log($"[Site] « {c.nom} » : {targets.Count} étagères ({prefilled} pleines), {c.nbRobots} robots, " +
                      $"humains {c.TotalHumains} = {c.preparateursCartons} cartons / {c.preparateursEtageres} étagères / {c.preparateursCommandes} commandes, " +
                      $"{loading.Count} places de chargement, {storage.Count} places de stockage, {c.nbComptoirs} comptoirs × {c.nbEtageresParComptoir}.");
        }

        private void Start()
        {
            var c = Config;
            var network = FindAnyObjectByType<ConveyorNetwork>();
            if (network != null)
            {
                network.ScaleConveyorSpeed(c.vitesseTapis / 0.5f);
                network.StationStrategy = c.choixPoste == PosteStrategy.Tourniquet ? 1 : 0;
                network.ProductsPerCarton = c.articlesParCarton;
                // --- Postes de préparation : une ligne ouverte = au moins un préparateur de cartons.
                var stations = network.Stations.Where(s => s != null).ToList();
                LignesOuvertes = Mathf.Min(c.lignesOuvertes, c.preparateursCartons, stations.Count);
                for (int i = 0; i < stations.Count; i++)
                {
                    var st = stations[i];
                    bool open = i < LignesOuvertes;
                    st.IsOpen = open;
                    st.CartonCapacity = c.articlesParCarton;
                    // Préparateurs répartis sur les lignes ouvertes ; un 2e préparateur sur une ligne accélère le prélèvement (× 0,6).
                    int here = open ? c.preparateursCartons / LignesOuvertes + (i < c.preparateursCartons % LignesOuvertes ? 1 : 0) : 0;
                    st.PickTime = c.dureePrelevement * (here >= 2 ? 0.6f : 1f);
                    if (st.Operator != null)
                    {
                        // Le modèle est souvent sous un parent « Worker (n) » à l'échelle 1 : on agit sur ce parent.
                        var body = st.Operator.transform;
                        if (body.parent != null && body.parent.childCount == 1) body = body.parent;
                        body.gameObject.SetActive(open);
                        if (open && here >= 2)
                        {
                            var helper = Instantiate(body.gameObject, body.position + body.right * 0.75f, body.rotation, body.parent);
                            helper.name = st.name + "_Aide";
                        }
                    }
                }
            }
        }

        private Transform Child(string name) { var g = new GameObject(name); g.transform.SetParent(_root, false); return g.transform; }

        private static ShelfSlot Slot(Transform parent, string name, Vector3 p, float yaw, ShelfSlot.SlotKind kind)
        {
            var g = new GameObject(name); g.transform.SetParent(parent, false);
            g.transform.SetPositionAndRotation(new Vector3(p.x, 0f, p.z), Quaternion.Euler(0f, yaw, 0f));
            var s = g.AddComponent<ShelfSlot>(); s.Kind = kind;
            return s;
        }

        private static Transform Point(Transform parent, string name, Vector3 p)
        {
            var g = new GameObject(name); g.transform.SetParent(parent, false); g.transform.position = p; return g.transform;
        }

        private static Vector3 Snap(Vector3 p, int agentType)
        {
            var f = new NavMeshQueryFilter { agentTypeID = agentType, areaMask = NavMesh.AllAreas };
            return NavMesh.SamplePosition(p, out var hit, 2f, f) ? hit.position : p;
        }
    }
}
