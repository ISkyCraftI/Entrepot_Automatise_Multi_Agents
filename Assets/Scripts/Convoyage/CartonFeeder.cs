using UnityEngine;

namespace Entrepot.Convoyage
{
    /// <summary>
    /// Source infinie de cartons vides : pose un carton au début de la ligne cible dès qu'il y a la place,
    /// sans dépasser <see cref="_maxOnLine"/> cartons sur la ligne. Les cartons « sortent de nulle part ».
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CartonFeeder : MonoBehaviour
    {
        [SerializeField] private GameObject _cartonPrefab;
        [SerializeField] private ConveyorLine _target;
        [Tooltip("Temps minimal entre deux cartons (s).")]
        [SerializeField] private float _interval = 2f;
        [SerializeField] private int _maxOnLine = 3;
        [SerializeField] private bool _feeding = true;

        private float _timer;

        public ConveyorLine Target { get => _target; set => _target = value; }
        public GameObject CartonPrefab { get => _cartonPrefab; set => _cartonPrefab = value; }
        public int Created { get; private set; }

        private void Update()
        {
            if (!_feeding || _target == null || _cartonPrefab == null) return;
            _timer += Time.deltaTime;
            if (_timer < _interval || _target.Count >= _maxOnLine || !_target.CanInsert(0f)) return;
            _timer = 0f;
            var go = Instantiate(_cartonPrefab, _target.PointAt(0f), _cartonPrefab.transform.rotation);
            go.name = "Carton_" + (++Created);
            var it = ConveyorItem.Attach(go, ConveyorItem.ItemKind.Carton);
            _target.TryInsert(it, 0f);
        }
    }
}
