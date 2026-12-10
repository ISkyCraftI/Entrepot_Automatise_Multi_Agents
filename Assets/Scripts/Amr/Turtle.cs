using System.Linq;
using System;
using Entrepot.Humains;
using UnityEngine;
using UnityEngine.AI;
using Entrepot.Simulation;

namespace Entrepot.Amr
{
    /// <summary>Horodatages d'une mission terminée, sans modifier la machine à états.</summary>
    [Serializable]
    public sealed class MissionTiming
    {
        public string ShelfName, DestinationKind;
        public float AssignedAt, AtShelf, PickedAt, AtDestination, CompletedAt;
    }

    /// <summary>
    /// Robot-tortue (AMR) : il passe sous une étagère, la soulève, la porte jusqu'à un emplacement et la repose.
    /// Pendant le transport, l'étagère tourne doucement vers l'orientation de l'emplacement d'arrivée ;
    /// à la dépose, elle est recalée au centre de l'emplacement (le robot n'a pas besoin d'arriver pile dessus).
    /// <para>Machine à états : Idle (au chargeur, recharge) → VersEtagere → Levage → Transport → Depose → RetourChargeur.</para>
    /// <para>Sécurité : le robot ralentit quand un humain est devant lui, s'arrête s'il est trop près.
    /// Un contact à vitesse non nulle est un accident : l'humain tombe, la gravité dépend de la vitesse du robot.</para>
    /// </summary>
    [RequireComponent(typeof(NavMeshAgent))]
    public sealed class Turtle : MonoBehaviour
    {
        public enum State { Idle, VersEtagere, Levage, Transport, Depose, RetourChargeur, AttenteMission }

        /// <summary>Sécurité active pour tous les robots (touche S du panneau pour comparer).</summary>
        public static bool SafetyEnabled = true;

        [SerializeField] private Transform _lift;          // Plateau_Levant du modèle
        [SerializeField] private float _liftHeight = 0.03f;
        [SerializeField] private float _liftTime = 1.2f;
        [SerializeField] private float _speed = 1.0f;
        [Header("Batterie (%)")]
        [Range(0f, 100f)] public float batterie = 100f;
        [SerializeField] private float _consumptionPerMeter = 0.2f;
        [SerializeField] private float _consumptionPerLift = 0.5f;
        [SerializeField] private float _chargeRate = 2f;        // %/s au chargeur
        [SerializeField] private float _minBatteryForJob = 30f;
        [Header("Sécurité humains")]
        [SerializeField] private float _slowDistance = 2.5f;
        [SerializeField] private float _slowFactor = 0.35f;
        [Tooltip("Distance centre robot – centre humain en dessous de laquelle il y a contact (robot seul).")]
        [SerializeField] private float _contactDistance = 0.72f;
        [Tooltip("Idem quand le robot porte une étagère (elle dépasse du robot).")]
        [SerializeField] private float _contactDistanceLoaded = 0.95f;
        [SerializeField] private float _minImpactSpeed = 0.15f;
        [Tooltip("Écart minimal (m) entre le robot et un humain : en dessous, le robot ne s'approche plus.")]
        [SerializeField] private float _minClearance = 0.15f;
        [Tooltip("Temps avant contact (s) sous lequel le robot s'arrête.")]
        [SerializeField] private float _ttcStop = 1.0f;
        [Tooltip("Temps avant contact (s) sous lequel le robot ralentit.")]
        [SerializeField] private float _ttcSlow = 2.0f;

        /// <summary>Étagère portée (diagramme : Turtle.carriedShelf).</summary>
        public Shelf carriedShelf;

        public State CurrentState { get; private set; } = State.Idle;
        public bool IsAvailable => (CurrentState == State.Idle || CurrentState == State.AttenteMission) &&
            batterie >= (CurrentState == State.Idle ? Mathf.Max(_minBatteryForJob, ChargeReleaseLevel) : _minBatteryForJob) && _pauseUntil <= Time.time;
        public float DistanceTravelled { get; private set; }
        /// <summary>Mètres parcourus au sol, séparés selon la présence d'une étagère.</summary>
        public float EmptyDistanceTravelled { get; private set; }
        public float LoadedDistanceTravelled { get; private set; }
        /// <summary>Sous-ensemble de la distance à vide consacré au retour au chargeur.</summary>
        public float ReturnDistanceTravelled { get; private set; }
        public int JobsDone { get; private set; }
        public System.Collections.Generic.List<MissionTiming> CompletedMissions { get; } = new System.Collections.Generic.List<MissionTiming>();
        public float CurrentMissionAssignedAt => _mission != null ? _mission.AssignedAt : -1f;
        public bool ChainJobs { get; set; }
        public bool ReplanWhenStalled { get; set; }
        public TrafficStrategy TrafficPolicy { get; set; }
        public bool TrafficHolding { get; internal set; }
        public bool TrafficDetouring { get; internal set; }
        public float TrafficWaitTime { get; private set; }
        internal NavMeshAgent Navigation => _agent;
        internal Vector3 MissionGoal => TravelGoal;
        internal float StalledFor => _noProgressFor;
        internal bool CanNavigate => CurrentState == State.VersEtagere || CurrentState == State.Transport || CurrentState == State.RetourChargeur;
        internal bool HumanSafetyHold => _safetyHold;
        internal void ResetNavigationProgress() { _bestRemaining = float.PositiveInfinity; _noProgressFor = 0f; }
        public int PathReplans { get; private set; }
        /// <summary>Temps dans un état de déplacement ; exclut levage, dépose et recharge.</summary>
        public float TravelTime { get; private set; }
        /// <summary>Arrêt à moins de 0,05 m/s au-delà de deux secondes consécutives.</summary>
        public float BlockedTravelTime { get; private set; }
        public float HumanSafetyBlockedTime { get; private set; }
        /// <summary>Autres arrêts : la cause (trafic, chemin, batterie…) reste à diagnostiquer.</summary>
        public float OtherBlockedTime { get; private set; }
        public float NoProgressTime { get; private set; }
        public int ChainedJobs { get; private set; }
        public int EnergyRejectedJobs { get; private set; }
        public float MinimumBattery { get; private set; } = 100f;
        public float ChargingTime { get; private set; }
        /// <summary>Seuil de départ à la borne ; le seuil d'enchaînement reste inchangé.</summary>
        public float ChargeReleaseLevel { get; set; } = 30f;
        public float ActiveChargingTime { get; private set; }
        public float ChargeEnergyAdded { get; private set; }
        public int ChargeReturns { get; private set; }
        public int ChargeVisits { get; private set; }
        public bool YieldingToHuman { get; private set; }
        public Vector3 Home => _home;
        /// <summary>Temps passé en mission (hors attente au chargeur), pour le taux d'utilisation.</summary>
        public float BusyTime { get; private set; }
        public float Speed { get => _speed; set { _speed = value; if (_agent != null) _agent.speed = value; } }
        public float ConsumptionPerMeter { get => _consumptionPerMeter; set => _consumptionPerMeter = value; }

        private NavMeshAgent _agent;
        private Vector3 _home;
        private Shelf _target;
        private ShelfSlot _destination;
        private Action<Turtle> _onDone;
        private float _timer;
        private Vector3 _lastPos;
        private Vector3 _liftRest;
        private Shelf _leaving;
        private Vector3 _shelfOffset;
        private Vector3 _dropFrom;
        private Quaternion _dropFromRot;
        private float _pauseUntil;
        private float _lastFactor = 1f;
        private bool _safetyHold;
        private MissionTiming _mission;
        private State _progressState = State.Idle;
        private float _bestRemaining = float.PositiveInfinity;
        private float _noProgressFor, _stoppedFor, _lastReplanAt;

        private void Awake()
        {
            _agent = GetComponent<NavMeshAgent>();
            _agent.speed = _speed;
            _agent.avoidancePriority = 50;   // même priorité que les humains : chacun contourne l'autre (la sécurité robot reste la règle)
            _home = transform.position;
            _lastPos = transform.position;
            if (_lift != null) _liftRest = _lift.localPosition;
        }

        private void OnEnable() => RobotTraffic.Register(this);
        private void OnDisable() => RobotTraffic.Unregister(this);

        /// <summary>Nouvelle mission : aller chercher <paramref name="shelf"/> et la poser sur <paramref name="destination"/>.</summary>
        public bool Assign(Shelf shelf, ShelfSlot destination, Action<Turtle> onDone = null)
        {
            if (!IsAvailable || shelf == null || destination == null) return false;
            if (ChainJobs && !CanCompleteAndReturn(shelf.transform.position, destination.transform.position))
            { EnergyRejectedJobs++; return false; }
            if (CurrentState == State.AttenteMission) ChainedJobs++;
            _target = shelf; _destination = destination; _onDone = onDone;
            _mission = new MissionTiming { ShelfName = shelf.name, DestinationKind = destination.Kind.ToString(),
                AssignedAt = Time.time, AtShelf = -1f, PickedAt = -1f, AtDestination = -1f, CompletedAt = -1f };
            shelf.Reserved = true;
            destination.Reserved = true;
            shelf.SetObstacle(false);
            _agent.isStopped = false;
            _agent.SetDestination(Flat(shelf.transform.position));
            CurrentState = State.VersEtagere;
            return true;
        }

        // Les points sont projetés près des étagères pour tenir compte du carving.
        // Marge de trajet de 25 %, connecteurs aux points et réserve de 10 %.
        private float EstimatedPathLength(Vector3 from, Vector3 to)
        {
            var filter = new NavMeshQueryFilter { agentTypeID = _agent.agentTypeID, areaMask = _agent.areaMask };
            NavMeshHit a, b;
            if (!NavMesh.SamplePosition(Flat(from), out a, 1.5f, filter) ||
                !NavMesh.SamplePosition(Flat(to), out b, 1.5f, filter)) return float.PositiveInfinity;
            var path = new NavMeshPath();
            if (!NavMesh.CalculatePath(a.position, b.position, filter, path) || path.status != NavMeshPathStatus.PathComplete)
                return float.PositiveInfinity;
            float length = Vector3.Distance(Flat(from), a.position) + Vector3.Distance(Flat(to), b.position);
            for (int i = 1; i < path.corners.Length; i++) length += Vector3.Distance(path.corners[i - 1], path.corners[i]);
            return length;
        }

        /// <summary>
        /// Temps nominal pour rejoindre l'étagère, sans anticipation du trafic.
        /// Le même calcul de trajet sert déjà au contrôle de réserve de batterie.
        /// </summary>
        public float EstimatedPickupSeconds(Shelf shelf)
        {
            if (!IsAvailable || shelf == null || _agent == null || !_agent.isOnNavMesh || _speed <= 0f)
                return float.PositiveInfinity;
            return EstimatedPathLength(transform.position, shelf.transform.position) / _speed;
        }

        /// <summary>Trajet robot → étagère → destination et deux manutentions, hors trafic.</summary>
        public float EstimatedMissionSeconds(Shelf shelf, ShelfSlot destination)
        {
            if (destination == null) return float.PositiveInfinity;
            float pickup = EstimatedPickupSeconds(shelf);
            if (float.IsPositiveInfinity(pickup)) return pickup;
            return pickup + EstimatedPathLength(shelf.transform.position, destination.transform.position) / _speed + 2f * _liftTime;
        }

        private bool CanCompleteAndReturn(Vector3 shelf, Vector3 destination)
        {
            float length = EstimatedPathLength(transform.position, shelf) + EstimatedPathLength(shelf, destination)
                         + EstimatedPathLength(destination, _home);
            return batterie >= length * _consumptionPerMeter * 1.25f + _consumptionPerLift + 10f;
        }

        private void ReturnHome()
        {
            ChargeReturns++;
            _agent.isStopped = false;
            _agent.SetDestination(_home);
            CurrentState = State.RetourChargeur;
        }

        private static Vector3 Flat(Vector3 p) => new Vector3(p.x, 0f, p.z);
        private Vector3 TravelGoal => CurrentState == State.VersEtagere && _target != null ? _target.transform.position
            : CurrentState == State.Transport && _destination != null ? _destination.transform.position : _home;

        // remainingDistance peut décrire un ancien chemin ou seulement un chemin partiel.
        // Valider la proximité du vrai but avant le levage, la dépose ou la recharge.
        private bool Arrived(float tol) => !_agent.pathPending && Flat(transform.position - TravelGoal).sqrMagnitude <= tol * tol;

        private void ObserveTravel(float dt, float speedNow)
        {
            bool travelling = CurrentState == State.VersEtagere || CurrentState == State.Transport || CurrentState == State.RetourChargeur;
            if (_progressState != CurrentState)
            {
                _progressState = CurrentState; _bestRemaining = float.PositiveInfinity;
                _noProgressFor = 0f; _stoppedFor = 0f; _lastReplanAt = Time.time;
            }
            if (!travelling) return;
            TravelTime += dt;
            _stoppedFor = speedNow < 0.05f ? _stoppedFor + dt : 0f;
            if (_stoppedFor > 2f)
            {
                BlockedTravelTime += dt;
                if (_safetyHold && batterie > 0f && _pauseUntil <= Time.time) HumanSafetyBlockedTime += dt;
                else OtherBlockedTime += dt;
            }
            // Un chemin complet donne une distance tenant compte des détours.
            // Sinon, suivre la distance au but en attendant un chemin valide.
            float remaining = !_agent.pathPending && _agent.hasPath && _agent.pathStatus == NavMeshPathStatus.PathComplete
                ? _agent.remainingDistance : Vector3.Distance(Flat(transform.position), Flat(TravelGoal));
            if (remaining < _bestRemaining - 0.2f)
            { _bestRemaining = remaining; _noProgressFor = 0f; }
            else _noProgressFor += dt;
            if (_noProgressFor >= 8f) NoProgressTime += dt;
            // Conserver la mission, la charge et ses réservations. La sécurité humaine
            // garde la priorité ; aucun déplacement forcé ni recharge hors de la borne.
            if (ReplanWhenStalled && _noProgressFor >= 8f && Time.time - _lastReplanAt >= 8f &&
                !_agent.pathPending && !_safetyHold && batterie > 0f)
            {
                _agent.SetDestination(Flat(TravelGoal));
                _lastReplanAt = Time.time;
                PathReplans++;
            }
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (CurrentState != State.Idle) BusyTime += dt;
            float moved = Vector3.Distance(transform.position, _lastPos);
            float speedNow = dt > 0f ? moved / dt : 0f;
            _lastPos = transform.position;
            DistanceTravelled += moved;
            if (carriedShelf == null) EmptyDistanceTravelled += moved;
            else LoadedDistanceTravelled += moved;
            if (CurrentState == State.RetourChargeur) ReturnDistanceTravelled += moved;
            batterie = Mathf.Max(0f, batterie - moved * _consumptionPerMeter);

            MinimumBattery = Mathf.Min(MinimumBattery, batterie);
            UpdateSafety(speedNow);
            ObserveTravel(dt, speedNow);
            RobotTraffic.Tick();
            if (TrafficHolding)
            {
                TrafficWaitTime += dt;
                if (!_safetyHold) { _agent.isStopped = true; _agent.velocity = Vector3.zero; }
            }

            if (_leaving != null)
            {
                // Un autre robot a pu reprendre l'étagère entre-temps : elle ne doit pas redevenir un obstacle sous lui.
                if (_leaving.Carrier != null || _leaving.Reserved) _leaving = null;
                else if (Vector3.Distance(Flat(transform.position), Flat(_leaving.transform.position)) > 1.3f)
                { _leaving.SetObstacle(true); _leaving = null; }
            }

            if (carriedShelf != null && CurrentState == State.Transport)
            {
                var p = transform.position;
                var target = _destination != null ? _destination.transform.rotation : carriedShelf.transform.rotation;
                carriedShelf.transform.SetPositionAndRotation(new Vector3(p.x, _liftHeight, p.z) + _shelfOffset,
                    Quaternion.RotateTowards(carriedShelf.transform.rotation, target, 45f * dt));
            }

            // Une manœuvre garde la mission et sa charge ; seul son trajet est temporaire.
            // Ne pas déclarer une arrivée au but de mission pendant le dégagement.
            if (CanNavigate && (TrafficHolding || TrafficDetouring)) return;
            switch (CurrentState)
            {
                case State.Idle:
                    ChargingTime += dt;
                    float beforeCharge = batterie;
                    if (batterie < 100f) ActiveChargingTime += dt;
                    batterie = Mathf.Min(100f, batterie + _chargeRate * dt);
                    ChargeEnergyAdded += batterie - beforeCharge;
                    break;

                case State.VersEtagere:
                    if (Arrived(0.6f)) { if (_mission != null) _mission.AtShelf = Time.time; _agent.isStopped = true; _agent.velocity = Vector3.zero; _timer = 0f; CurrentState = State.Levage; }
                    break;

                case State.Levage:
                    _timer += dt;
                    SetLift(Mathf.Clamp01(_timer / _liftTime));
                    if (_timer < _liftTime) break;
                    batterie -= _consumptionPerLift;
                    if (_mission != null) _mission.PickedAt = Time.time;
                    carriedShelf = _target;
                    _shelfOffset = Flat(_target.transform.position - transform.position);
                    if (_target.Slot != null) { _target.Slot.Occupant = null; _target.Slot = null; }
                    _target.Carrier = this;
                    _agent.isStopped = false;
                    _agent.SetDestination(Flat(_destination.transform.position));
                    CurrentState = State.Transport;
                    break;

                case State.Transport:
                    _shelfOffset = Vector3.MoveTowards(_shelfOffset, Vector3.zero, 0.2f * dt);
                    if (Arrived(_destination.Tolerance))
                    {
                        if (_mission != null) _mission.AtDestination = Time.time;
                        _agent.isStopped = true; _agent.velocity = Vector3.zero; _timer = 0f;
                        _dropFrom = carriedShelf.transform.position; _dropFromRot = carriedShelf.transform.rotation;
                        CurrentState = State.Depose;
                    }
                    break;

                case State.Depose:
                    _timer += dt;
                    float k = Mathf.Clamp01(_timer / _liftTime);
                    SetLift(1f - k);
                    var d = _destination.transform;
                    carriedShelf.transform.SetPositionAndRotation(Vector3.Lerp(_dropFrom, new Vector3(d.position.x, 0f, d.position.z), k),
                                                                  Quaternion.Slerp(_dropFromRot, d.rotation, k));
                    if (_timer < _liftTime) break;
                    var shelf = carriedShelf;
                    carriedShelf = null;
                    shelf.Carrier = null;
                    shelf.Slot = _destination;
                    shelf.Reserved = false;
                    _destination.Occupant = shelf;
                    _destination.Reserved = false;
                    _leaving = shelf;
                    if (_mission != null) { _mission.CompletedAt = Time.time; CompletedMissions.Add(_mission); _mission = null; }
                    JobsDone++;
                    var cb = _onDone; _onDone = null; _target = null; _destination = null;
                    if (ChainJobs && batterie >= _minBatteryForJob)
                    {
                        _agent.isStopped = true;
                        _timer = 0f;
                        CurrentState = State.AttenteMission;
                    }
                    else ReturnHome();
                    cb?.Invoke(this);
                    break;

                case State.AttenteMission:
                    // L'ordonnanceur tourne toutes les 0,5 s. Aucune recharge loin de la borne.
                    _timer += dt;
                    if (_timer >= 1f) ReturnHome();
                    break;

                case State.RetourChargeur:
                    if (Arrived(0.25f)) { ChargeVisits++; CurrentState = State.Idle; }
                    break;
            }
        }

        /// <summary>
        /// Sécurité humains. Pour chaque humain proche (même étage) :
        /// <list type="bullet">
        /// <item>Temps avant contact (TTC) = écart / vitesse de rapprochement (robot et humain). TTC &lt; 1 s : arrêt ;
        /// TTC &lt; 2 s : ralentissement. Un humain qui fonce vers le robot l'arrête donc aussi.</item>
        /// <item>Écart minimal : sous <see cref="_minClearance"/>, le robot ne peut plus avancer vers l'humain.</item>
        /// <item>Humain devant à moins de <see cref="_slowDistance"/> : vitesse réduite.</item>
        /// </list>
        /// Choc = contact alors que le robot avance vers l'humain ; la gravité dépend de cette vitesse.
        /// </summary>
        // Trace des dernières images (diagnostic des accidents).
        private readonly string[] _trace = new string[8];
        private int _traceIdx;

        private void UpdateSafety(float speedNow)
        {
            string nearest = null; float nd = float.MaxValue;
            var avoidance = SafetyEnabled ? ObstacleAvoidanceType.MedQualityObstacleAvoidance : ObstacleAvoidanceType.NoObstacleAvoidance;
            if (_agent.obstacleAvoidanceType != avoidance) _agent.obstacleAvoidanceType = avoidance;
            float contact = carriedShelf != null ? _contactDistanceLoaded : _contactDistance;
            var vel = _agent.velocity; vel.y = 0f;
            bool teleport = vel.magnitude > _speed * 1.5f;   // recalage NavMesh, pas un vrai mouvement
            var fwd = vel.sqrMagnitude > 0.01f ? vel.normalized : transform.forward;
            fwd.y = 0f;
            // Direction voulue (prochain coin du chemin), indépendante de la vitesse du moment. Avec la vitesse seule,
            // un robot arrêté (v = 0) se croyait libre à l'image suivante et avançait par à-coups vers l'humain.
            var intent = _agent.hasPath ? _agent.steeringTarget - transform.position : Vector3.zero;
            intent.y = 0f;
            intent = intent.sqrMagnitude > 1e-4f ? intent.normalized : fwd;
            bool travelling = CurrentState == State.VersEtagere || CurrentState == State.Transport || CurrentState == State.RetourChargeur;
            bool moving = _agent.hasPath && travelling;
            float factor = 1f;
            foreach (var h in HumanAgent.All)
            {
                if (h == null || h.IsDown) continue;
                if (Mathf.Abs(h.transform.position.y - transform.position.y) > 1.5f) continue;   // autre étage
                var d = h.transform.position - transform.position; d.y = 0f;
                float dist = d.magnitude;
                if (dist > _slowDistance + 2f || dist < 1e-3f) continue;
                var dir = d / dist;
                float robotToward = Vector3.Dot(vel, dir);
                // Accident = le robot roulait (il n'était pas à l'arrêt de sécurité) et avançait vers l'humain.
                // Un humain qui marche dans un robot arrêté n'est pas compté.
                if (!teleport && _lastFactor > 0f && dist < contact && robotToward > _minImpactSpeed && !h.RecentlyHitBy(this))
                {
                    float impact = Mathf.Min(robotToward, _speed);
                    var a = AccidentRegistry.Record(name, h.name, impact);
                    Debug.Log("[Accident trace] " + name + "\n" + string.Join("\n", Enumerable.Range(1, _trace.Length).Select(k => _trace[(_traceIdx + k) % _trace.Length])));
                    Debug.Log($"[Accident détail] {name} état={CurrentState} pos={transform.position:F2} v={vel:F2} | {h.name} pos={h.transform.position:F2} v={h.Velocity:F2} dist={dist:F2} dt={Time.deltaTime:F3} cédait={YieldingToHuman}");
                    h.Knockdown(this, dir, a.Gravity);
                    _pauseUntil = Time.time + 3f;
                    factor = 0f;
                    continue;
                }
                if (!SafetyEnabled) continue;
                float gap = dist - contact;
                float intentToward = moving ? Vector3.Dot(intent, dir) : 0f;
                if (dist < nd && dist < 2.5f) { nd = dist; nearest = $"{h.name} d={dist:F2} gap={gap:F2} rT={robotToward:F2} iT={intentToward:F2} hv={h.Velocity.magnitude:F2}"; }
                var hv = h.Velocity; hv.y = 0f;
                // Écart prévu à la prochaine image : le pas de temps peut être grand (simulation accélérée).
                float planned = Mathf.Max(robotToward, intentToward * _speed);
                float gapNext = gap - (Mathf.Max(0f, planned) + Mathf.Max(0f, -Vector3.Dot(hv, dir))) * Time.deltaTime * 1.5f;
                if ((gap < _minClearance || gapNext < _minClearance) && (robotToward > 0f || intentToward > 0.2f)) { factor = 0f; continue; }
                float closing = robotToward - Vector3.Dot(hv, dir);
                if (closing > 0.05f)
                {
                    float ttc = Mathf.Max(0f, gap) / closing;
                    if (ttc < _ttcStop) { factor = 0f; continue; }
                    if (ttc < _ttcSlow) factor = Mathf.Min(factor, _slowFactor);
                }
                if (Mathf.Max(Vector3.Dot(fwd, dir), intentToward) > 0.25f && dist < _slowDistance) factor = Mathf.Min(factor, _slowFactor);
            }
            if (nd < 2.5f)
            {
                _traceIdx = (_traceIdx + 1) % _trace.Length;
                _trace[_traceIdx] = $"t={Time.time:F2} st={CurrentState} pos={transform.position:F2} v={vel.magnitude:F2} f={factor:F2} | {nearest}";
            }
            if (_pauseUntil > Time.time) factor = 0f;
            if (batterie <= 0f) factor = 0f;   // batterie vide : le robot est en panne
            YieldingToHuman = factor < 1f && batterie > 0f;
            _agent.speed = _speed * factor;
            _lastFactor = factor;
            // Arrêt de sécurité : isStopped, sinon l'évitement des autres agents fait encore glisser le robot.
            if (factor == 0f)
            {
                _agent.velocity = Vector3.zero;
                if (travelling) { _agent.isStopped = true; _safetyHold = true; }
            }
            else
            {
                // hasPath peut être temporairement faux pendant un recalcul NavMesh.
                // L'état de mission décide de la reprise, sinon un arrêt peut rester
                // verrouillé après la disparition du danger et du marqueur _safetyHold.
                _safetyHold = false;
                if (travelling) _agent.isStopped = false;
                // Freinage franc malgré l'accélération limitée de l'agent.
                if (_agent.velocity.sqrMagnitude > _agent.speed * _agent.speed) _agent.velocity = _agent.velocity.normalized * _agent.speed;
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
