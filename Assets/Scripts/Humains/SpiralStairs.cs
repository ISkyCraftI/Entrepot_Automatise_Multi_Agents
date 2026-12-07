using System.Collections.Generic;
using UnityEngine;

namespace Entrepot.Humains
{
    /// <summary>
    /// Escalier hélicoïdal : décrit le chemin suivi par un humain qui l'emprunte
    /// (approche au sol → hélice → sortie à l'étage). Utilisé avec un NavMeshLink sur le même objet.
    /// Angles en degrés, mesurés depuis +X vers +Z autour du centre (position de l'objet).
    /// </summary>
    public sealed class SpiralStairs : MonoBehaviour
    {
        [SerializeField] private float _pathRadius = 0.45f;
        [SerializeField] private float _thetaBottom = 216f;
        [SerializeField] private float _thetaTop = 810f;
        [SerializeField] private float _yBottom;
        [SerializeField] private float _yTop = 4.1f;
        [Tooltip("Points au sol et à l'étage (extrémités du NavMeshLink), en coordonnées locales.")]
        [SerializeField] private Vector3 _bottomOutside;
        [SerializeField] private Vector3 _topOutside;
        [SerializeField] private int _segments = 64;

        private readonly List<Vector3> _pts = new();
        private readonly List<float> _cum = new();

        public float Length { get { Build(); return _cum.Count > 0 ? _cum[^1] : 0f; } }

        public void Configure(float radius, float thetaBottom, float thetaTop, float yBottom, float yTop, Vector3 bottomOutside, Vector3 topOutside)
        {
            _pathRadius = radius; _thetaBottom = thetaBottom; _thetaTop = thetaTop; _yBottom = yBottom; _yTop = yTop;
            _bottomOutside = bottomOutside; _topOutside = topOutside;
            _pts.Clear();
        }

        public Vector3 HelixLocal(float thetaDeg, float y)
        {
            float a = thetaDeg * Mathf.Deg2Rad;
            return new Vector3(Mathf.Cos(a) * _pathRadius, y, Mathf.Sin(a) * _pathRadius);
        }

        public Vector3 BottomOutsideWorld => transform.TransformPoint(_bottomOutside);
        public Vector3 TopOutsideWorld => transform.TransformPoint(_topOutside);

        private void Build()
        {
            if (_pts.Count > 0) return;
            _pts.Add(transform.TransformPoint(_bottomOutside));
            for (int i = 0; i <= _segments; i++)
            {
                float t = i / (float)_segments;
                _pts.Add(transform.TransformPoint(HelixLocal(Mathf.Lerp(_thetaBottom, _thetaTop, t), Mathf.Lerp(_yBottom, _yTop, t))));
            }
            _pts.Add(transform.TransformPoint(_topOutside));
            _cum.Clear();
            float L = 0f;
            _cum.Add(0f);
            for (int i = 1; i < _pts.Count; i++) { L += Vector3.Distance(_pts[i - 1], _pts[i]); _cum.Add(L); }
        }

        /// <summary>Point du chemin à la distance <paramref name="d"/> depuis le bas (m), et direction de marche.</summary>
        public Vector3 Evaluate(float d, out Vector3 forward)
        {
            Build();
            d = Mathf.Clamp(d, 0f, _cum[^1]);
            int i = 1;
            while (i < _cum.Count - 1 && _cum[i] < d) i++;
            float seg = _cum[i] - _cum[i - 1];
            forward = (_pts[i] - _pts[i - 1]).normalized;
            return Vector3.Lerp(_pts[i - 1], _pts[i], seg > 0f ? (d - _cum[i - 1]) / seg : 1f);
        }

        private void OnDrawGizmosSelected()
        {
            _pts.Clear();
            Build();
            Gizmos.color = Color.yellow;
            for (int i = 1; i < _pts.Count; i++) Gizmos.DrawLine(_pts[i - 1], _pts[i]);
            _pts.Clear();
        }
    }
}
