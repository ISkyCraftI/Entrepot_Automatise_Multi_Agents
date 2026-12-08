using System.Collections.Generic;
using Entrepot.Modele;
using Entrepot.Preparation;
using Entrepot.Stock;
using UnityEngine;

namespace Entrepot.Convoyage
{
    /// <summary>
    /// Câblage du réseau de convoyage :
    /// élévateurs → ligne principale (mezzanine) → dérivation vers le poste choisi ;
    /// cartons pleins des postes → ligne principale → colimaçon → carrousel au sol (boucle sans fin).
    /// Règle d'affectation provisoire (à remplacer par l'ordonnanceur) : le poste qui a le moins de bacs affectés.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ConveyorNetwork : MonoBehaviour
    {
        public static ConveyorNetwork Instance { get; private set; }

        [SerializeField] private ConveyorLine _mainLine;
        [SerializeField] private ConveyorLine _spiral;
        [SerializeField] private ConveyorLine _carousel;
        [SerializeField] private float _carouselEntryS;
        [SerializeField] private PickStation[] _stations = new PickStation[0];
        [Header("Cartons pleins déjà présents au lancement")]
        [SerializeField] private GameObject _cartonPrefab;
        [SerializeField] private int _prefillCarousel = 16;
        [SerializeField] private int _prefillSpiral = 6;
        [SerializeField] private int _prefillMainLine = 10;
        [SerializeField] private int _productsPerCarton = 4;
        [SerializeField] private int _seed = 21;

        private StockManager _stock;
        private readonly Dictionary<PickStation, int> _assigned = new();

        public ConveyorLine MainLine => _mainLine;
        public IReadOnlyList<PickStation> Stations => _stations;
        public int CartonsOnCarousel => _carousel != null ? _carousel.Count : 0;

        private void Awake()
        {
            Instance = this;
            _stock = FindAnyObjectByType<StockManager>();
        }

        private void Start()
        {
            if (_mainLine == null) return;
            for (int i = 0; i < _stations.Length; i++)
            {
                var st = _stations[i];
                if (st == null) continue;
                st.Index = i;
                _assigned[st] = 0;
                int idx = i;
                if (st.BinLane != null)
                    _mainLine.AddTap(_mainLine.ClosestS(st.BinLane.PointAt(0f)), st.BinLane, 0f,
                        it => it.Kind == ConveyorItem.ItemKind.Bac && it.Destination == idx);
                if (st.CartonOut != null)
                {
                    float sMerge = _mainLine.ClosestS(st.CartonOut.PointAt(st.CartonOut.Length));
                    st.CartonOut.EndHandler = it => _mainLine.TryInsert(it, sMerge);
                }
                st.BinReturned += s => _assigned[s] = Mathf.Max(0, _assigned[s] - 1);
            }
            // Un bac qui arriverait en bout de ligne (aucun poste) retourne au stock.
            _mainLine.EndHandler = it => it.Kind == ConveyorItem.ItemKind.Bac && ReturnBin(it.gameObject);
            if (_spiral != null && _carousel != null)
                _spiral.EndHandler = it => _carousel.TryInsert(it, _carouselEntryS);
            Prefill();
        }

        /// <summary>Pose des cartons pleins sur le carrousel, le colimaçon et la fin de la ligne principale.</summary>
        private void Prefill()
        {
            if (_cartonPrefab == null) return;
            var rng = new System.Random(_seed);
            int made = 0;
            void Fill(ConveyorLine line, int count, float s0, float s1)
            {
                if (line == null || count <= 0 || s1 <= s0) return;
                float step = (s1 - s0) / count;
                for (int i = 0; i < count; i++)
                {
                    float s = s0 + step * (i + 0.5f);
                    if (!line.CanInsert(s)) continue;
                    var go = Instantiate(_cartonPrefab, line.PointAt(s), _cartonPrefab.transform.rotation);
                    go.name = "Carton_Initial_" + (++made);
                    var it = ConveyorItem.Attach(go, ConveyorItem.ItemKind.Carton);
                    for (int k = 0; k < _productsPerCarton; k++) it.Products.Add(Product.FromSku(rng.Next(1, 600)));
                    it.Contents = it.Products.Count;
                    line.TryInsert(it, s);
                }
            }
            if (_carousel != null) Fill(_carousel, _prefillCarousel, 0f, _carousel.Length);
            if (_spiral != null) Fill(_spiral, _prefillSpiral, 1f, _spiral.Length - 1f);
            float lastMerge = 0f;
            foreach (var st in _stations)
                if (st != null && st.CartonOut != null) lastMerge = Mathf.Max(lastMerge, _mainLine.ClosestS(st.CartonOut.PointAt(st.CartonOut.Length)));
            Fill(_mainLine, _prefillMainLine, lastMerge + 1f, _mainLine.Length - 0.5f);
        }

        private bool ReturnBin(GameObject go) => _stock != null && _stock.ReturnToStock(go);

        /// <summary>Un élévateur pose un bac sur la ligne principale. false = pas de place, réessayer plus tard.</summary>
        public bool AcceptFromLift(GameObject bin)
        {
            if (_mainLine == null) return false;
            float s = _mainLine.ClosestS(bin.transform.position);
            if (!_mainLine.CanInsert(s)) return false;
            var item = ConveyorItem.Attach(bin, ConveyorItem.ItemKind.Bac);
            var st = ChooseStation();
            item.Destination = st != null ? st.Index : -1;
            if (st != null) _assigned[st]++;
            return _mainLine.TryInsert(item, s);
        }

        /// <summary>Choix du poste : 0 = le moins chargé, 1 = tourniquet (chacun son tour).</summary>
        public int StationStrategy { get; set; }
        private int _roundRobin;

        private PickStation ChooseStation()
        {
            var open = new List<PickStation>();
            foreach (var st in _stations) if (st != null && st.IsOpen) open.Add(st);
            if (open.Count == 0) return null;
            if (StationStrategy == 1) return open[_roundRobin++ % open.Count];
            PickStation best = null;
            foreach (var st in open)
                if (best == null || _assigned[st] < _assigned[best]) best = st;
            return best;
        }

        public GameObject CartonPrefab => _cartonPrefab;
        public int ProductsPerCarton { get => _productsPerCarton; set => _productsPerCarton = Mathf.Max(1, value); }

        private readonly Dictionary<ConveyorLine, float> _baseSpeed = new Dictionary<ConveyorLine, float>();

        /// <summary>Multiplie la vitesse de tous les tapis (lignes, colimaçon, carrousel, postes) par rapport à leur réglage de scène.</summary>
        public void ScaleConveyorSpeed(float factor)
        {
            foreach (var l in FindObjectsByType<ConveyorLine>())
            {
                if (!_baseSpeed.TryGetValue(l, out var b)) _baseSpeed[l] = b = l.Speed;
                l.Speed = b * factor;
            }
        }

        public int CartonsPrepared { get { int n = 0; foreach (var st in _stations) if (st != null) n += st.CartonsDone; return n; } }

        public int AssignedTo(PickStation st) => st != null && _assigned.TryGetValue(st, out int n) ? n : 0;
    }
}
