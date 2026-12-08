using System.Collections.Generic;
using UnityEngine;

namespace Entrepot.Amr
{
    /// <summary>Un choc entre un robot et un humain.</summary>
    public readonly struct Accident
    {
        public readonly float Time;
        public readonly string Robot, Human;
        public readonly float ImpactSpeed;   // m/s
        public readonly int Gravity;         // 1 (léger) à 10 (très grave)

        public Accident(float time, string robot, string human, float speed, int gravity)
        { Time = time; Robot = robot; Human = human; ImpactSpeed = speed; Gravity = gravity; }

        public string Level => Gravity >= 7 ? "grave" : Gravity >= 4 ? "moyen" : "léger";
        public override string ToString() => $"{Time:F0} s : {Robot} → {Human}, {ImpactSpeed:F2} m/s, gravité {Gravity} ({Level})";
    }

    /// <summary>
    /// Registre des accidents (KPI de sécurité). Gravité : proportionnelle à la vitesse du robot au moment du choc,
    /// 10 à <see cref="SpeedForMaxGravity"/> m/s (2 m/s) et au-delà : un robot à 1 m/s donne 5, un robot ralenti près d'un humain 2.
    /// </summary>
    public static class AccidentRegistry
    {
        public static float SpeedForMaxGravity = 2.0f;

        private static readonly List<Accident> _log = new List<Accident>();
        public static IReadOnlyList<Accident> Log => _log;
        public static int Total => _log.Count;
        public static int GravityTotal { get; private set; }
        public static int GravityMax { get; private set; }

        public static event System.Action<Accident> Recorded;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetOnPlay() { Reset(); Recorded = null; }

        /// <summary>Remet les compteurs à zéro (nouvelle simulation dans la même session de jeu).</summary>
        public static void Reset() { _log.Clear(); GravityTotal = 0; GravityMax = 0; }

        public static int GravityFor(float speed) => Mathf.Clamp(Mathf.CeilToInt(10f * speed / SpeedForMaxGravity), 1, 10);

        public static Accident Record(string robot, string human, float speed)
        {
            var a = new Accident(Time.time, robot, human, speed, GravityFor(speed));
            _log.Add(a);
            GravityTotal += a.Gravity;
            GravityMax = Mathf.Max(GravityMax, a.Gravity);
            Debug.LogWarning("[Accident] " + a);
            Recorded?.Invoke(a);
            return a;
        }
    }
}
