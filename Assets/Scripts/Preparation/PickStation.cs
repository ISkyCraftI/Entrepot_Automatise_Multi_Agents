using System;
using Entrepot.Convoyage;
using Entrepot.Modele;
using Entrepot.Stock;
using UnityEngine;

namespace Entrepot.Preparation
{
    /// <summary>
    /// Poste de préparation Goods-to-Person (agent). Quand un bac source et un carton sont présentés,
    /// l'opérateur prélève quelques articles (un toutes les <see cref="_pickTime"/> s) :
    /// le bac repart ensuite (retour au stock), le carton plein part vers le colimaçon.
    /// Règles de commande provisoires : 1 à 3 articles par bac, <see cref="_cartonCapacity"/> articles par carton.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PickStation : MonoBehaviour
    {
        public enum State { WaitingLoads, Picking, Releasing }

        [Header("Lignes du poste")]
        [SerializeField] private ConveyorLine _binLane;     // voie arrière → plateau bac
        [SerializeField] private ConveyorLine _binReturn;   // plateau → sortie bac (téléportation au stock)
        [SerializeField] private ConveyorLine _cartonIn;    // entrée carton → plateau carton
        [SerializeField] private ConveyorLine _cartonOut;   // plateau carton → ligne principale
        [Header("Opérateur")]
        [SerializeField] private Animator _operator;
        [SerializeField] private float _pickTime = 2.5f;
        [SerializeField] private int _cartonCapacity = 4;
        [SerializeField] private int _seed = 11;

        public int Index { get; set; } = -1;
        /// <summary>Ligne ouverte : elle reçoit des bacs. Une ligne fermée n'a pas de préparateur.</summary>
        public bool IsOpen { get; set; } = true;
        public float PickTime { get => _pickTime; set => _pickTime = value; }
        public int CartonCapacity { get => _cartonCapacity; set => _cartonCapacity = value; }
        public Animator Operator { get => _operator; set => _operator = value; }
        public State CurrentState { get; private set; } = State.WaitingLoads;
        public int PicksDone { get; private set; }
        public int CartonsDone { get; private set; }
        public int BinsDone { get; private set; }
        public ConveyorLine BinLane => _binLane;
        public ConveyorLine CartonOut => _cartonOut;
        public event Action<PickStation> BinReturned;

        private static readonly int PickParam = Animator.StringToHash("Prelevement");
        private StockManager _stock;
        private System.Random _rng;
        private ConveyorItem _bin, _carton;
        private int _toPick;
        private float _timer;

        private void Awake()
        {
            _stock = FindAnyObjectByType<StockManager>();
            _rng = new System.Random(_seed + name.GetHashCode());
        }

        private void Start()
        {
            if (_binReturn != null) _binReturn.EndHandler = ReturnBin;
        }

        private bool ReturnBin(ConveyorItem it)
        {
            if (_stock == null || !_stock.ReturnToStock(it.gameObject)) return false;
            BinsDone++;
            BinReturned?.Invoke(this);
            return true;
        }

        private void Update()
        {
            switch (CurrentState)
            {
                case State.WaitingLoads:
                    if (_binLane == null || _cartonIn == null) return;
                    if (_binLane.Head == null || _cartonIn.Head == null) return;
                    _bin = _binLane.Head;
                    _carton = _cartonIn.Head;
                    _toPick = Mathf.Min(_rng.Next(1, 4), Available(_bin));
                    _timer = 0f;
                    CurrentState = State.Picking;
                    SetAnim(true);
                    break;

                case State.Picking:
                    if (_toPick <= 0) { CurrentState = State.Releasing; SetAnim(false); break; }
                    _timer += Time.deltaTime;
                    if (_timer < _pickTime) break;
                    _timer = 0f;
                    int sku = TakeOneItem(_bin);
                    _carton.Contents++;
                    _carton.Products.Add(Product.FromSku(sku));
                    PicksDone++;
                    _toPick--;
                    if (_carton.Contents >= _cartonCapacity) { CurrentState = State.Releasing; SetAnim(false); }
                    break;

                case State.Releasing:
                    // Le bac repart dès que le retour a de la place ; le carton seulement s'il est plein.
                    if (_bin != null && _binReturn != null && _binReturn.TryInsert(_bin, 0f))
                    { _binLane.Remove(_bin); _bin = null; }
                    if (_carton != null && _carton.Contents >= _cartonCapacity && _cartonOut != null && _cartonOut.TryInsert(_carton, 0f))
                    { _cartonIn.Remove(_carton); _carton = null; CartonsDone++; }
                    bool cartonDone = _carton == null || _carton.Contents < _cartonCapacity;
                    if (_bin == null && cartonDone) { _carton = null; CurrentState = State.WaitingLoads; }
                    break;
            }
        }

        private int Available(ConveyorItem bin)
        {
            var data = _stock != null ? _stock.GetTransitBin(bin.gameObject) : null;
            if (data == null) return 0;
            int n = 0;
            foreach (var c in data.Compartments) n += c.Quantity;
            return n;
        }

        private int TakeOneItem(ConveyorItem bin)
        {
            var data = _stock != null ? _stock.GetTransitBin(bin.gameObject) : null;
            if (data == null) return 0;
            foreach (var c in data.Compartments)
                if (c.Quantity > 0) { c.Quantity--; return c.Sku; }
            return 0;
        }

        private void SetAnim(bool picking)
        {
            if (_operator != null && _operator.runtimeAnimatorController != null) _operator.SetBool(PickParam, picking);
        }
    }
}
