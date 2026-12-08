using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace Entrepot.Humains
{
    /// <summary>
    /// Humain qui circule dans l'entrepôt (agent NavMesh « Humain ») : il choisit une destination au hasard
    /// (au sol ou à l'étage), y marche, fait une pause, puis repart. Il évite les autres agents et les obstacles
    /// (étagères, robots). Il emprunte l'escalier hélicoïdal via son NavMeshLink.
    /// Comportement provisoire, à remplacer par des tâches de l'ordonnanceur.
    /// </summary>
    [RequireComponent(typeof(NavMeshAgent))]
    public sealed class HumanAgent : MonoBehaviour
    {
        [SerializeField] private Animator _animator;
        [SerializeField] private Vector2 _pause = new Vector2(2f, 6f);
        [Range(0f, 1f)]
        [SerializeField] private float _upstairsChance = 0.35f;
        [SerializeField] private Bounds _groundArea = new Bounds(new Vector3(8f, 0f, 14f), new Vector3(52f, 1f, 30f));
        [SerializeField] private Bounds _upperArea = new Bounds(new Vector3(-6f, 4.1f, 17f), new Vector3(26f, 1f, 12f));
        [Tooltip("Vitesse de marche dans l'escalier (m/s le long du chemin).")]
        [SerializeField] private float _stairSpeed = 0.7f;
        [SerializeField] private int _seed = 3;

        private static readonly int SpeedParam = Animator.StringToHash("Vitesse");
        private NavMeshAgent _agent;
        private float _waitUntil;
        private bool _waiting;
        private SpiralStairs _stairs;
        private float _stairDist;
        private bool _stairUp;
        private System.Random _rng;
        private bool _controlled;

        /// <summary>Tous les humains actifs (utilisé par les robots pour la sécurité).</summary>
        public static readonly List<HumanAgent> All = new List<HumanAgent>();
        private bool _down;
        private Vector3 _lastDest;
        private Object _lastHitBy;
        private float _lastHitTime = -99f;

        /// <summary>L'humain est à terre après un choc.</summary>
        public bool IsDown => _down;
        public Vector3 Velocity => _agent != null && _agent.isOnNavMesh ? _agent.velocity : Vector3.zero;
        public int TimesHit { get; private set; }
        public bool RecentlyHitBy(Object robot) => _lastHitBy == robot && Time.time - _lastHitTime < 6f;

        private void OnEnable() { if (!All.Contains(this)) All.Add(this); }
        private void OnDisable() => All.Remove(this);

        /// <summary>Choc avec un robot : l'humain tombe dans la direction <paramref name="dir"/>, reste à terre puis se relève.</summary>
        public void Knockdown(Object robot, Vector3 dir, int gravity)
        {
            _lastHitBy = robot; _lastHitTime = Time.time; TimesHit++;
            if (!_down) StartCoroutine(Fall(dir, 3f + 0.6f * gravity));
        }

        private IEnumerator Fall(Vector3 dir, float groundTime)
        {
            _down = true;
            _agent.isStopped = true;
            _agent.updatePosition = false;
            _agent.updateRotation = false;
            _agent.updateUpAxis = false;   // sinon l'agent remet le corps à la verticale
            if (_animator != null) _animator.enabled = false;
            dir.y = 0f; if (dir.sqrMagnitude < 1e-4f) dir = transform.forward;
            dir.Normalize();
            var standing = Quaternion.LookRotation(-dir, Vector3.up);                    // face au robot
            var lying = Quaternion.AngleAxis(-90f, Vector3.Cross(Vector3.up, dir)) * standing;
            for (float t = 0f; t < 0.35f; t += Time.deltaTime) { transform.rotation = Quaternion.Slerp(standing, lying, t / 0.35f); yield return null; }
            transform.rotation = lying;
            yield return new WaitForSeconds(groundTime);
            for (float t = 0f; t < 0.8f; t += Time.deltaTime) { transform.rotation = Quaternion.Slerp(lying, standing, t / 0.8f); yield return null; }
            transform.rotation = standing;
            if (_animator != null) _animator.enabled = true;
            _agent.Warp(transform.position);
            _agent.updatePosition = true;
            _agent.updateRotation = true;
            _agent.updateUpAxis = true;
            _agent.isStopped = false;
            _down = false;
            if (_controlled) _agent.SetDestination(_lastDest); else PickDestination();
        }

        /// <summary>Piloté par une tâche (Operator) : plus de promenade aléatoire.</summary>
        public bool Controlled => _controlled;
        public bool HasArrived => _agent != null && !_agent.pathPending && !_agent.isOnOffMeshLink
                                  && _agent.remainingDistance <= _agent.stoppingDistance + 0.15f;

        /// <summary>Va à un point précis (tâche). Le comportement aléatoire est suspendu jusqu'à <see cref="Release"/>.</summary>
        public void MoveTo(Vector3 p)
        {
            _controlled = true;
            _waiting = false;
            var filter = new NavMeshQueryFilter { agentTypeID = _agent.agentTypeID, areaMask = NavMesh.AllAreas };
            if (NavMesh.SamplePosition(p, out var hit, 1.5f, filter)) p = hit.position;
            _lastDest = p;
            if (_down) return;   // appliquée quand il se relève
            _agent.isStopped = false;
            _agent.SetDestination(p);
        }

        /// <summary>Fin de tâche : reprend le comportement aléatoire après une courte pause.</summary>
        public void Release()
        {
            _controlled = false;
            _waiting = true;
            _waitUntil = Time.time + 1f;
        }

        private void Awake()
        {
            _agent = GetComponent<NavMeshAgent>();
            _agent.autoTraverseOffMeshLink = false;
            _agent.avoidancePriority = 50;   // même priorité que les robots : un humain contourne aussi un robot arrêté
            if (_animator == null) _animator = GetComponentInChildren<Animator>();
            if (_animator != null) _animator.applyRootMotion = false;
            _rng = new System.Random(_seed + name.GetHashCode());
        }

        private void Start() => PickDestination();

        private void Update()
        {
            if (_down) return;
            float speed;
            if (_agent.isOnOffMeshLink) speed = TraverseLink();
            else
            {
                speed = _agent.velocity.magnitude;
                if (_stairs != null) _stairs = null;
                if (_controlled) goto anim;
                bool arrived = !_agent.pathPending && _agent.remainingDistance <= _agent.stoppingDistance + 0.1f;
                if (arrived && !_waiting) { _waiting = true; _waitUntil = Time.time + Mathf.Lerp(_pause.x, _pause.y, (float)_rng.NextDouble()); }
                if (_waiting && Time.time >= _waitUntil) { _waiting = false; PickDestination(); }
            }
            anim:
            if (_animator != null && _animator.runtimeAnimatorController != null) _animator.SetFloat(SpeedParam, speed);
        }

        private float TraverseLink()
        {
            var data = _agent.currentOffMeshLinkData;
            if (_stairs == null)
            {
                var owner = data.owner as Component;
                _stairs = owner != null ? owner.GetComponent<SpiralStairs>() : null;
                if (_stairs == null) _stairs = FindAnyObjectByType<SpiralStairs>();
                if (_stairs == null) { _agent.CompleteOffMeshLink(); return 0f; }
                _stairUp = data.endPos.y > data.startPos.y;
                _stairDist = 0f;
            }
            _stairDist += _stairSpeed * Time.deltaTime;
            float L = _stairs.Length;
            float d = _stairUp ? _stairDist : L - _stairDist;
            var p = _stairs.Evaluate(d, out var fwd);
            if (!_stairUp) fwd = -fwd;
            transform.position = p;
            fwd.y = 0f;
            if (fwd.sqrMagnitude > 1e-4f) transform.rotation = Quaternion.LookRotation(fwd.normalized, Vector3.up);
            if (_stairDist >= L)
            {
                _agent.CompleteOffMeshLink();
                _agent.Warp(_stairUp ? _stairs.TopOutsideWorld : _stairs.BottomOutsideWorld);
                _agent.SetDestination(_agent.destination);
                _stairs = null;
            }
            return _stairSpeed;
        }

        private void PickDestination()
        {
            var filter = new NavMeshQueryFilter { agentTypeID = _agent.agentTypeID, areaMask = NavMesh.AllAreas };
            for (int attempt = 0; attempt < 20; attempt++)
            {
                var area = _rng.NextDouble() < _upstairsChance ? _upperArea : _groundArea;
                var p = new Vector3(
                    area.min.x + (float)_rng.NextDouble() * area.size.x,
                    area.center.y,
                    area.min.z + (float)_rng.NextDouble() * area.size.z);
                if (!NavMesh.SamplePosition(p, out var hit, 1.5f, filter)) continue;
                var path = new NavMeshPath();
                if (!NavMesh.CalculatePath(_agent.nextPosition, hit.position, filter, path) || path.status != NavMeshPathStatus.PathComplete) continue;
                _agent.SetPath(path);
                return;
            }
            _waiting = true;
            _waitUntil = Time.time + 1f;
        }
    }
}
