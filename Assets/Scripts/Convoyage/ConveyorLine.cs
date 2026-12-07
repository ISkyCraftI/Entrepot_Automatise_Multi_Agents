using System;
using System.Collections.Generic;
using UnityEngine;

namespace Entrepot.Convoyage
{
    /// <summary>
    /// Tronçon de convoyeur à accumulation : les charges suivent une polyligne à vitesse constante
    /// et ne s'approchent jamais à moins de <see cref="Pitch"/> l'une de l'autre.
    /// <list type="bullet">
    /// <item>Points : enfants « Point_xx » (ou tableau de points locaux, ex. le colimaçon).</item>
    /// <item>Boucle : la ligne est fermée (carrousel), les charges tournent sans fin.</item>
    /// <item>Dérivations (<see cref="Tap"/>) : à une abscisse donnée, une charge qui remplit la condition
    /// passe sur une autre ligne ; si la ligne cible est pleine, elle attend et bloque celles derrière.</item>
    /// <item>Bout de ligne : transfert vers <see cref="Next"/> ou appel de <see cref="EndHandler"/>.</item>
    /// </list>
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ConveyorLine : MonoBehaviour
    {
        [SerializeField] private bool _loop;
        [SerializeField] private float _speed = 0.5f;
        [SerializeField] private float _pitch = 0.75f;
        [Tooltip("Oriente la charge selon le sens du tapis.")]
        [SerializeField] private bool _alignItems = true;
        [Tooltip("Points en coordonnées locales. Vide = enfants « Point_xx ».")]
        [SerializeField] private Vector3[] _localPoints = Array.Empty<Vector3>();
        [Tooltip("Ligne qui reçoit les charges en bout de ligne.")]
        [SerializeField] private ConveyorLine _next;
        [SerializeField] private float _nextEntryS;
        [Tooltip("Boucle : la charge quitte le carrousel après ce nombre de tours (0 = jamais). Elle est alors « récupérée ».")]
        [SerializeField] private int _maxLaps;

        public sealed class Tap
        {
            public float S;
            public ConveyorLine Target;
            public float TargetS;
            public Func<ConveyorItem, bool> Accepts;
        }

        /// <summary>Appelé quand une charge atteint le bout (sans <see cref="Next"/>). true = la charge quitte la ligne.</summary>
        public Func<ConveyorItem, bool> EndHandler;

        private readonly List<ConveyorItem> _items = new();   // triées par S décroissant (tête en premier)
        private readonly List<Tap> _taps = new();
        private Vector3[] _pts = Array.Empty<Vector3>();
        private float[] _cum = Array.Empty<float>();
        private float _len;
        private bool _built;

        public bool Loop => _loop;
        public float Speed { get => _speed; set => _speed = value; }
        public float Pitch => _pitch;
        public float Length { get { Build(); return _len; } }
        public int Count => _items.Count;
        /// <summary>Charges retirées du carrousel après <see cref="_maxLaps"/> tours (KPI).</summary>
        public int Collected { get; private set; }
        public IReadOnlyList<ConveyorItem> Items => _items;
        public ConveyorLine Next { get => _next; set => _next = value; }
        public float NextEntryS { get => _nextEntryS; set => _nextEntryS = value; }

        /// <summary>Charge arrêtée en bout de ligne (lignes ouvertes uniquement).</summary>
        public ConveyorItem Head => !_loop && _items.Count > 0 && _items[0].S >= _len - 1e-3f ? _items[0] : null;

        public void SetLocalPoints(Vector3[] pts) { _localPoints = pts; _built = false; Build(); }

        public void AddTap(float s, ConveyorLine target, float targetS, Func<ConveyorItem, bool> accepts)
        {
            _taps.Add(new Tap { S = s, Target = target, TargetS = targetS, Accepts = accepts });
            _taps.Sort((a, b) => a.S.CompareTo(b.S));
        }

        private void Awake() => Build();

        public void Build()
        {
            if (_built) return;
            var pts = new List<Vector3>();
            if (_localPoints != null && _localPoints.Length >= 2)
                foreach (var p in _localPoints) pts.Add(transform.TransformPoint(p));
            else
                foreach (Transform c in transform)
                    if (c.name.StartsWith("Point", StringComparison.Ordinal)) pts.Add(c.position);
            if (_loop && pts.Count > 2) pts.Add(pts[0]);
            _pts = pts.ToArray();
            _cum = new float[_pts.Length];
            _len = 0f;
            for (int i = 1; i < _pts.Length; i++) { _len += Vector3.Distance(_pts[i - 1], _pts[i]); _cum[i] = _len; }
            _built = _pts.Length >= 2;
        }

        // --- géométrie -----------------------------------------------------------------

        private int Segment(float s)
        {
            for (int i = 1; i < _pts.Length; i++) if (s <= _cum[i]) return i;
            return _pts.Length - 1;
        }

        public Vector3 PointAt(float s)
        {
            Build();
            if (_pts.Length == 0) return transform.position;
            if (_loop) s = Mathf.Repeat(s, _len);
            s = Mathf.Clamp(s, 0f, _len);
            int i = Segment(s);
            float seg = _cum[i] - _cum[i - 1];
            return Vector3.Lerp(_pts[i - 1], _pts[i], seg > 0f ? (s - _cum[i - 1]) / seg : 1f);
        }

        public Vector3 TangentAt(float s)
        {
            Build();
            if (_pts.Length < 2) return Vector3.forward;
            if (_loop) s = Mathf.Repeat(s, _len);
            int i = Segment(Mathf.Clamp(s, 0f, _len));
            return (_pts[i] - _pts[i - 1]).normalized;
        }

        /// <summary>Abscisse du point de la ligne le plus proche de <paramref name="world"/>.</summary>
        public float ClosestS(Vector3 world)
        {
            Build();
            float best = 0f, bestD = float.MaxValue;
            for (int i = 1; i < _pts.Length; i++)
            {
                Vector3 a = _pts[i - 1], b = _pts[i], ab = b - a;
                float t = ab.sqrMagnitude > 0f ? Mathf.Clamp01(Vector3.Dot(world - a, ab) / ab.sqrMagnitude) : 0f;
                float d = (a + ab * t - world).sqrMagnitude;
                if (d < bestD) { bestD = d; best = _cum[i - 1] + ab.magnitude * t; }
            }
            return best;
        }

        // --- charges -------------------------------------------------------------------

        private float Gap(float a, float b)
        {
            float d = Mathf.Abs(a - b);
            return _loop ? Mathf.Min(d, _len - d) : d;
        }

        public bool CanInsert(float s)
        {
            Build();
            if (!_built) return false;
            if (!_loop && (s < -1e-3f || s > _len + 1e-3f)) return false;
            foreach (var it in _items) if (Gap(it.S, s) < _pitch - 1e-3f) return false;
            return true;
        }

        public bool TryInsert(ConveyorItem it, float s)
        {
            if (!CanInsert(s)) return false;
            InsertSorted(it, _loop ? Mathf.Repeat(s, _len) : Mathf.Clamp(s, 0f, _len));
            return true;
        }

        private void InsertSorted(ConveyorItem it, float s)
        {
            if (it.Line != null && it.Line != this) it.Line.Remove(it);
            it.Line = this;
            it.S = s;
            it.Laps = 0;
            it.transform.SetParent(transform, true);
            int k = 0;
            while (k < _items.Count && _items[k].S > s) k++;
            _items.Insert(k, it);
            it.transform.position = PointAt(s);
        }

        public bool Remove(ConveyorItem it)
        {
            if (!_items.Remove(it)) return false;
            if (it.Line == this) it.Line = null;
            return true;
        }

        private void Place(ConveyorItem it, float dt)
        {
            it.transform.position = PointAt(it.S);
            if (!_alignItems) return;
            var t = TangentAt(it.S);
            t.y = 0f;
            if (t.sqrMagnitude < 1e-6f) return;
            var target = Quaternion.LookRotation(t.normalized, Vector3.up) * it.BaseRotation;
            it.transform.rotation = dt <= 0f ? target : Quaternion.RotateTowards(it.transform.rotation, target, 300f * dt);
        }

        private void Update()
        {
            if (!_built || _items.Count == 0) return;
            float dt = Time.deltaTime;
            if (_loop) UpdateLoop(dt); else UpdateLinear(dt);
        }

        private void UpdateLinear(float dt)
        {
            float limit = _len;
            for (int i = 0; i < _items.Count; i++)
            {
                var it = _items[i];
                if (it == null) { _items.RemoveAt(i--); continue; }
                float s0 = it.S, s1 = Mathf.Min(s0 + _speed * dt, limit);
                bool left = false;
                foreach (var tap in _taps)
                {
                    if (tap.S < s0 - 1e-4f || tap.S > s1 + 1e-4f) continue;
                    if (tap.Accepts != null && !tap.Accepts(it)) continue;
                    if (tap.Target.CanInsert(tap.TargetS)) { tap.Target.InsertSorted(it, tap.TargetS); left = true; }
                    else s1 = Mathf.Min(s1, tap.S);
                    break;
                }
                if (left) { i--; continue; }
                it.S = Mathf.Max(s0, s1);
                Place(it, dt);
                if (it.S >= _len - 1e-4f)
                {
                    if (_next != null)
                    {
                        if (_next.CanInsert(_nextEntryS)) { _next.InsertSorted(it, _nextEntryS); i--; continue; }
                    }
                    else if (EndHandler != null && EndHandler(it))
                    {
                        if (_items.Remove(it)) { if (it != null && it.Line == this) it.Line = null; }
                        i--; continue;
                    }
                }
                limit = it.S - _pitch;
            }
        }

        private void UpdateLoop(float dt)
        {
            int n = _items.Count;
            float tail = _items[n - 1].S;
            float prev = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                var it = _items[i];
                float limit = i == 0 ? (n > 1 ? tail + _len - _pitch : float.MaxValue) : prev - _pitch;
                float u = Mathf.Max(it.S, Mathf.Min(it.S + _speed * dt, limit));
                prev = u;
                it.S = u;
            }
            for (int i = _items.Count - 1; i >= 0; i--)
            {
                var it = _items[i];
                if (it.S >= _len) it.Laps++;
                if (_maxLaps > 0 && it.Laps >= _maxLaps)
                {
                    _items.RemoveAt(i);
                    Collected++;
                    Destroy(it.gameObject);
                    continue;
                }
                it.S = Mathf.Repeat(it.S, _len);
                Place(it, dt);
            }
            _items.Sort((a, b) => b.S.CompareTo(a.S));
        }

        private void OnDrawGizmos()
        {
            Gizmos.color = _loop ? new Color(0.2f, 0.8f, 1f) : new Color(1f, 0.6f, 0.1f);
            Vector3[] pts;
            if (Application.isPlaying && _built) pts = _pts;
            else
            {
                var l = new List<Vector3>();
                if (_localPoints != null && _localPoints.Length >= 2) foreach (var p in _localPoints) l.Add(transform.TransformPoint(p));
                else foreach (Transform c in transform) if (c.name.StartsWith("Point", StringComparison.Ordinal)) l.Add(c.position);
                if (_loop && l.Count > 2) l.Add(l[0]);
                pts = l.ToArray();
            }
            for (int i = 1; i < pts.Length; i++) Gizmos.DrawLine(pts[i - 1], pts[i]);
            if (pts.Length > 0) Gizmos.DrawWireSphere(pts[0], 0.1f);
        }
    }
}
