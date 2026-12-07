using System;
using UnityEngine;
using UnityEngine.AI;

namespace Entrepot.Amr
{
    /// <summary>
    /// Robot-tortue (AMR) : il passe sous une étagère, la soulève, la porte jusqu'à un emplacement et la repose.
    /// L'étagère garde son orientation pendant le transport (le robot tourne dessous).
    /// Machine à états : Idle (au chargeur, recharge) → VersEtagere → Levage → Transport → Depose → RetourChargeur.
    /// La batterie baisse avec la distance parcourue ; le Scheduler n'affecte que les robots assez chargés.
    /// </summary>
    [RequireComponent(typeof(NavMeshAgent))]
    public sealed class Turtle : MonoBehaviour
    {
        public enum State { Idle, VersEtagere, Levage, Transport, Depose, RetourChargeur }

        [SerializeField] private Transform _lift;          // Plateau_Levant du modèle
        [SerializeField] private float _liftHeight = 0.03f;
        [SerializeField] private float _liftTime = 1.2f;
        [Header("Batterie (%)")]
        [Range(0f, 100f)] public float batterie = 100f;
        [SerializeField] private float _consumptionPerMeter = 0.5f;
        [SerializeField] private float _consumptionPerLift = 0.5f;
        [SerializeField] private float _chargeRate = 2f;        // %/s au chargeur
        [SerializeField] private float _minBatteryForJob = 30f;

        /// <summary>Étagère portée (diagramme : Turtle.carriedShelf).</summary>
        public Shelf carriedShelf;

        public State CurrentState { get; private set; } = State.Idle;
        public bool IsAvailable => CurrentState == State.Idle && batterie >= _minBatteryForJob;
        public float DistanceTravelled { get; private set; }
        public int JobsDone { get; private set; }

        private NavMeshAgent _agent;
        private Vector3 _home;
        private Quaternion _homeRot;
        private Shelf _target;
        private ShelfSlot _destination;
        private Action<Turtle> _onDone;
        private float _timer;
        private Vector3 _lastPos;
        private Vector3 _liftRest;
        private Shelf _leaving;          // étagère posée : son obstacle revient quand le robot est sorti dessous
        private Quaternion _shelfRot;

        private void Awake()
        {
            _agent = GetComponent<NavMeshAgent>();
            _home = transform.position;
            _homeRot = transform.rotation;
            _lastPos = transform.position;
            if (_lift != null) _liftRest = _lift.localPosition;
        }

        /// <summary>Nouvelle mission : aller chercher <paramref name="shelf"/> et la poser sur <paramref name="destination"/>.</summary>
        public bool Assign(Shelf shelf, ShelfSlot destination, Action<Turtle> onDone = null)
        {
            if (!IsAvailable || shelf == null || destination == null) return false;
            _target = shelf; _destination = destination; _onDone = onDone;
            shelf.Reserved = true;
            destination.Reserved = true;
            shelf.SetObstacle(false);
            _agent.isStopped = false;
            _agent.SetDestination(Flat(shelf.transform.position));
            CurrentState = State.VersEtagere;
            return true;
        }

        private static Vector3 Flat(Vector3 p) => new Vector3(p.x, 0f, p.z);

        private bool Arrived(float tol = 0.12f) => !_agent.pathPending && _agent.remainingDistance <= tol;

        private void Update()
        {
            float dt = Time.deltaTime;
            float moved = Vector3.Distance(transform.position, _lastPos);
            _lastPos = transform.position;
            DistanceTravelled += moved;
            batterie = Mathf.Max(0f, batterie - moved * _consumptionPerMeter);

            if (_leaving != null && Vector3.Distance(Flat(transform.position), Flat(_leaving.transform.position)) > 1.3f)
            { _leaving.SetObstacle(true); _leaving = null; }

            if (carriedShelf != null)
            {
                var p = transform.position;
                carriedShelf.transform.SetPositionAndRotation(new Vector3(p.x, _liftHeight, p.z), _shelfRot);
            }

            switch (CurrentState)
            {
                case State.Idle:
                    batterie = Mathf.Min(100f, batterie + _chargeRate * dt);
                    break;

                case State.VersEtagere:
                    if (Arrived()) { _agent.isStopped = true; _timer = 0f; CurrentState = State.Levage; }
                    break;

                case State.Levage:
                    _timer += dt;
                    SetLift(Mathf.Clamp01(_timer / _liftTime));
                    if (_timer < _liftTime) break;
                    batterie -= _consumptionPerLift;
                    carriedShelf = _target;
                    _shelfRot = _target.transform.rotation;
                    if (_target.Slot != null) { _target.Slot.Occupant = null; _target.Slot = null; }
                    _target.Carrier = this;
                    _agent.isStopped = false;
                    _agent.SetDestination(Flat(_destination.transform.position));
                    CurrentState = State.Transport;
                    break;

                case State.Transport:
                    if (Arrived()) { _agent.isStopped = true; _timer = 0f; CurrentState = State.Depose; }
                    break;

                case State.Depose:
                    _timer += dt;
                    SetLift(1f - Mathf.Clamp01(_timer / _liftTime));
                    if (_timer < _liftTime) break;
                    var shelf = carriedShelf;
                    carriedShelf = null;
                    var d = _destination.transform.position;
                    shelf.transform.position = new Vector3(d.x, 0f, d.z);
                    shelf.Carrier = null;
                    shelf.Slot = _destination;
                    shelf.Reserved = false;
                    _destination.Occupant = shelf;
                    _destination.Reserved = false;
                    _leaving = shelf;
                    JobsDone++;
                    var cb = _onDone; _onDone = null; _target = null; _destination = null;
                    _agent.isStopped = false;
                    _agent.SetDestination(_home);
                    CurrentState = State.RetourChargeur;
                    cb?.Invoke(this);
                    break;

                case State.RetourChargeur:
                    if (Arrived(0.2f)) { CurrentState = State.Idle; }
                    break;
            }
        }

        private void SetLift(float t)
        {
            if (_lift == null) return;
            _lift.localPosition = _liftRest;
            _lift.position += Vector3.up * (_liftHeight * t);
        }
    }
}
