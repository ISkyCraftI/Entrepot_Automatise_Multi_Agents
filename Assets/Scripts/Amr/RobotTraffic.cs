using System;
using System.Collections.Generic;
using System.Linq;
using Entrepot.Simulation;
using UnityEngine;
using UnityEngine.AI;

namespace Entrepot.Amr
{
    [Serializable]
    public sealed class TrafficCounters
    {
        public int Conflicts, YieldAttempts, YieldStarted, YieldFinished, YieldTimeouts, NoEscape;
        public int ReservationRequests, ReservationDenied;
        public float RetreatDistance;
    }

    /// <summary>
    /// Coordination logique, sans modifier la géométrie ni les réservations d'étagères.
    /// Les commandes passent par le NavMesh ; la sécurité humaine reste dans Turtle.
    /// </summary>
    public static class RobotTraffic
    {
        private sealed class RobotData
        {
            public Turtle Robot;
            public readonly TrafficCounters Counters = new TrafficCounters();
            public readonly List<Vector3> History = new List<Vector3>();
            public float RetryAfter, RequestAt = -1f;
            public Vector3 LastRetreatPosition;
        }
        private sealed class Encounter
        {
            public Turtle Winner, Yielder;
            public Vector3 Escape;
            public float StartedAt, PassingAt = -1f;
        }
        private sealed class Lease { public Turtle Owner; public float Until; }
        private static readonly Dictionary<Turtle, RobotData> Robots = new Dictionary<Turtle, RobotData>();
        private static readonly List<Encounter> Encounters = new List<Encounter>();
        private static readonly Dictionary<Vector2Int, Lease> Leases = new Dictionary<Vector2Int, Lease>();
        private static float _nextTick = -1f;
        public static int ActiveEncounters => Encounters.Count;
        public static int ActiveLeases => Leases.Count;
        public static TrafficCounters Counters(Turtle robot) => Robots[robot].Counters;

        public static void Register(Turtle robot)
        {
            if (!Robots.ContainsKey(robot)) Robots.Add(robot, new RobotData { Robot = robot });
            _nextTick = -1f;
        }
        public static void Unregister(Turtle robot)
        {
            foreach (var e in Encounters.Where(e => e.Winner == robot || e.Yielder == robot).ToArray()) Finish(e, false);
            Release(robot); Robots.Remove(robot);
            if (Robots.Count == 0) { Leases.Clear(); Encounters.Clear(); _nextTick = -1f; }
        }
        private static bool Has(Turtle r, TrafficStrategy flag) => (r.TrafficPolicy & flag) != 0;
        private static Vector3 Flat(Vector3 p) => new Vector3(p.x, 0f, p.z);
        private static float Radius(Turtle r) => Mathf.Max(r.Navigation.radius, r.carriedShelf != null ? 0.65f : 0f);
        private static Vector2Int Cell(Vector3 p) => new Vector2Int(Mathf.FloorToInt(p.x), Mathf.FloorToInt(p.z));
        private static bool Navigable(Turtle r) => r != null && r.CanNavigate && r.Navigation != null && r.Navigation.enabled && r.Navigation.isOnNavMesh && r.batterie > 0f;
        private static Vector3 Direction(Turtle r)
        {
            var d = r.Navigation.hasPath ? Flat(r.Navigation.steeringTarget - r.transform.position) : Vector3.zero;
            return d.sqrMagnitude > 0.001f ? d.normalized : Flat(r.Navigation.desiredVelocity).normalized;
        }
        // Après 30 s sans progrès, l'ancienneté prend le pas sur le fait d'être chargé.
        private static float Score(Turtle r) => (r.StalledFor >= 30f ? 1000f + r.StalledFor : 0f)
            + (r.carriedShelf != null ? 100f : 0f)
            + (r.CurrentMissionAssignedAt >= 0f ? Mathf.Min(600f, Time.time - r.CurrentMissionAssignedAt) / 10f : 0f);
        public static int ComparePriority(Turtle a, Turtle b, bool dynamicPriority)
        {
            int score = dynamicPriority ? Score(b).CompareTo(Score(a)) : 0;
            return score != 0 ? score : StringComparer.Ordinal.Compare(a.name, b.name);
        }

        public static void Tick()
        {
            if (Time.time + 0.001f < _nextTick) return;
            _nextTick = Time.time + 0.2f;
            var all = Robots.Keys.Where(r => r != null).OrderBy(r => r.name, StringComparer.Ordinal).ToArray();
            foreach (var r in all)
            {
                r.TrafficHolding = false;
                var h = Robots[r].History;
                var p = Flat(r.transform.position);
                if (h.Count == 0 || Vector3.Distance(h[h.Count - 1], p) >= 0.5f)
                { h.Add(p); if (h.Count > 40) h.RemoveAt(0); }
            }
            var ranked = all.Where(Navigable).ToArray();
            Array.Sort(ranked, (a, b) => ComparePriority(a, b, true));
            foreach (var r in all)
                r.Navigation.avoidancePriority = Has(r, TrafficStrategy.Priorite)
                    ? (r.CanNavigate ? Mathf.Clamp(10 + Math.Max(0, Array.IndexOf(ranked, r)) * 7, 10, 90) : 95) : 50;
            foreach (var e in Encounters.ToArray()) UpdateEncounter(e);
            for (int i = 0; i < all.Length; i++) for (int j = i + 1; j < all.Length; j++)
            {
                var a = all[i]; var b = all[j];
                if (!Has(a, TrafficStrategy.Degagement) || !Has(b, TrafficStrategy.Degagement) ||
                    !Navigable(a) || !Navigable(b) || a.HumanSafetyHold || b.HumanSafetyHold ||
                    a.TrafficDetouring || b.TrafficDetouring || Encounters.Any(e => e.Winner == a || e.Winner == b) ||
                    Time.time < Robots[a].RetryAfter || Time.time < Robots[b].RetryAfter ||
                    Math.Max(a.StalledFor, b.StalledFor) < 8f) continue;
                var delta = Flat(b.transform.position - a.transform.position);
                if (delta.sqrMagnitude < 0.01f || delta.sqrMagnitude > 9f) continue;
                var direction = delta.normalized;
                if (Vector3.Dot(Direction(a), direction) < 0.2f || Vector3.Dot(Direction(b), -direction) < 0.2f) continue;
                NavMeshHit wall;
                if (a.Navigation.Raycast(b.transform.position, out wall)) continue;
                var winner = ComparePriority(a, b, Has(a, TrafficStrategy.Priorite)) <= 0 ? a : b;
                var yielder = winner == a ? b : a;
                Robots[a].Counters.Conflicts++; Robots[b].Counters.Conflicts++;
                TryYield(winner, yielder);
            }
            UpdateReservations(all);
        }

        private static void TryYield(Turtle winner, Turtle yielder)
        {
            var data = Robots[yielder]; data.Counters.YieldAttempts++;
            data.RetryAfter = Time.time + 5f;
            Vector3 escape; NavMeshPath path;
            if (!FindEscape(yielder, winner, out escape, out path)) { data.Counters.NoEscape++; return; }
            Release(winner); Release(yielder);
            if (!yielder.Navigation.SetPath(path)) { data.Counters.NoEscape++; return; }
            yielder.ResetNavigationProgress();
            yielder.TrafficDetouring = true;
            data.LastRetreatPosition = yielder.transform.position;
            data.Counters.YieldStarted++;
            Encounters.Add(new Encounter { Winner = winner, Yielder = yielder, Escape = escape, StartedAt = Time.time });
            winner.TrafficHolding = true;
        }

        private static float SegmentDistance(Vector3 p, Vector3 a, Vector3 b)
        {
            var d = b - a;
            float t = d.sqrMagnitude > 0.001f ? Mathf.Clamp01(Vector3.Dot(p - a, d) / d.sqrMagnitude) : 0f;
            return Vector3.Distance(p, a + t * d);
        }
        // Rechercher un refuge accessible près d'un point déjà parcouru. Une projection
        // est seulement un but de navigation ; la tortue parcourt réellement tout le trajet.
        private static bool FindEscape(Turtle yielder, Turtle winner, out Vector3 escape, out NavMeshPath bestPath)
        {
            escape = Vector3.zero; bestPath = null;
            var p = Flat(yielder.transform.position); var w = Flat(winner.transform.position);
            var forward = Direction(winner); var side = new Vector3(-forward.z, 0f, forward.x);
            var filter = new NavMeshQueryFilter { agentTypeID = yielder.Navigation.agentTypeID, areaMask = yielder.Navigation.areaMask };
            var candidates = new List<Vector3>();
            foreach (var h in Robots[yielder].History.AsEnumerable().Reverse())
            {
                float d = Vector3.Distance(h, p); if (d < 1.5f || d > 6f) continue;
                candidates.Add(h); candidates.Add(h + side * 1.5f); candidates.Add(h - side * 1.5f);
            }
            for (int back = 1; back <= 3; back++)
                for (int sign = -1; sign <= 1; sign += 2) candidates.Add(p + forward * back + side * (sign * 1.5f));
            float best = float.NegativeInfinity;
            foreach (var candidate in candidates)
            {
                NavMeshHit hit;
                if (!NavMesh.SamplePosition(candidate, out hit, 0.35f, filter)) continue;
                var goal = Flat(hit.position);
                float fromWinner = Vector3.Distance(goal, w);
                if (Vector3.Distance(goal, p) < 1.2f || fromWinner < Vector3.Distance(p, w) + 0.8f) continue;
                float clearance = Radius(yielder) + Radius(winner) + 0.2f;
                // Le refuge doit libérer le début du trajet du gagnant.
                if (SegmentDistance(goal, w, w + forward * 5f) < clearance) continue;
                if (Robots.Keys.Any(r => r != null && r != yielder && Vector3.Distance(Flat(r.transform.position), goal) < Radius(r) + Radius(yielder) + 0.15f)) continue;
                var path = new NavMeshPath();
                if (!NavMesh.CalculatePath(yielder.transform.position, hit.position, filter, path) || path.status != NavMeshPathStatus.PathComplete) continue;
                float length = 0f; bool crossesWinner = false;
                for (int i = 1; i < path.corners.Length; i++)
                {
                    length += Vector3.Distance(path.corners[i - 1], path.corners[i]);
                    // Si les robots sont déjà proches, autoriser une sortie qui ne
                    // réduit pas davantage leur écart initial.
                    if (SegmentDistance(w, Flat(path.corners[i - 1]), Flat(path.corners[i])) < Mathf.Min(clearance, Vector3.Distance(p, w) - 0.05f)) crossesWinner = true;
                }
                if (crossesWinner || length > 8f || length * yielder.ConsumptionPerMeter * 2f + 5f > yielder.batterie) continue;
                NavMeshHit edge; float space = NavMesh.FindClosestEdge(hit.position, out edge, filter) ? edge.distance : 0f;
                float score = Mathf.Min(2f, space) * 2f + fromWinner * 0.2f - length;
                if (score <= best) continue;
                best = score; escape = hit.position; bestPath = path;
            }
            return bestPath != null;
        }
        private static void UpdateEncounter(Encounter e)
        {
            if (!Navigable(e.Winner) || !Navigable(e.Yielder)) { Finish(e, true); return; }
            var data = Robots[e.Yielder];
            data.Counters.RetreatDistance += Vector3.Distance(data.LastRetreatPosition, e.Yielder.transform.position);
            data.LastRetreatPosition = e.Yielder.transform.position;
            if (e.PassingAt < 0f)
            {
                e.Winner.TrafficHolding = true;
                if (Vector3.Distance(Flat(e.Yielder.transform.position), Flat(e.Escape)) <= 0.4f)
                { e.PassingAt = Time.time; e.Winner.TrafficHolding = false; }
                else if (Time.time - e.StartedAt > 20f) Finish(e, false);
            }
            if (e.PassingAt >= 0f)
            {
                e.Yielder.TrafficHolding = true;
                if (Vector3.Distance(Flat(e.Winner.transform.position), Flat(e.Yielder.transform.position)) > 3.5f) Finish(e, true);
                else if (Time.time - e.PassingAt > 20f) Finish(e, false);
            }
        }
        private static void Finish(Encounter e, bool success)
        {
            Encounters.Remove(e);
            if (e.Winner != null) e.Winner.TrafficHolding = false;
            if (e.Yielder == null) return;
            e.Yielder.TrafficHolding = false; e.Yielder.TrafficDetouring = false;
            RobotData data;
            if (Robots.TryGetValue(e.Yielder, out data))
            { if (success) data.Counters.YieldFinished++; else data.Counters.YieldTimeouts++; data.RetryAfter = Time.time + 8f; }
            if (Navigable(e.Yielder)) { e.Yielder.Navigation.SetDestination(Flat(e.Yielder.MissionGoal)); e.Yielder.ResetNavigationProgress(); }
            Release(e.Yielder);
        }

        private static HashSet<Vector2Int> LookAhead(Turtle r)
        {
            var cells = new HashSet<Vector2Int>(); var origin = Cell(r.transform.position);
            var previous = Flat(r.transform.position); float budget = 3f;
            foreach (var corner in r.Navigation.path.corners)
            {
                var next = Flat(corner); float length = Vector3.Distance(previous, next);
                if (length < 0.001f) continue;
                float take = Mathf.Min(budget, length);
                for (float d = 0f; d <= take; d += 0.25f) cells.Add(Cell(Vector3.Lerp(previous, next, d / length)));
                cells.Add(Cell(Vector3.Lerp(previous, next, take / length)));
                budget -= take; if (budget <= 0f) break; previous = next;
            }
            cells.Remove(origin); return cells;
        }
        private static void Release(Turtle r)
        {
            foreach (var key in Leases.Where(kv => kv.Value.Owner == r).Select(kv => kv.Key).ToArray()) Leases.Remove(key);
        }
        private static void UpdateReservations(Turtle[] all)
        {
            foreach (var key in Leases.Where(kv => kv.Value.Owner == null || kv.Value.Until <= Time.time).Select(kv => kv.Key).ToArray()) Leases.Remove(key);
            var requests = all.Where(r => Navigable(r) && Has(r, TrafficStrategy.Reservation)).ToArray();
            Array.Sort(requests, (a, b) => {
                int p = Has(a, TrafficStrategy.Priorite) ? ComparePriority(a, b, true) : 0;
                if (p != 0) return p;
                float ta = Robots[a].RequestAt >= 0f ? Robots[a].RequestAt : Time.time;
                float tb = Robots[b].RequestAt >= 0f ? Robots[b].RequestAt : Time.time;
                int age = ta.CompareTo(tb); return age != 0 ? age : StringComparer.Ordinal.Compare(a.name, b.name);
            });
            foreach (var r in requests)
            {
                var data = Robots[r]; data.Counters.ReservationRequests++;
                if (r.TrafficHolding) continue;
                var wanted = LookAhead(r);
                bool blocked = r.Navigation.pathPending || wanted.Any(key =>
                    (Leases.ContainsKey(key) && Leases[key].Owner != r) ||
                    all.Any(other => other != r && Cell(other.transform.position) == key));
                if (blocked)
                {
                    r.TrafficHolding = true; data.Counters.ReservationDenied++;
                    if (data.RequestAt < 0f) data.RequestAt = Time.time;
                    continue;
                }
                // Acquisition atomique : aucun ajout avant validation de toute la demande.
                Release(r);
                foreach (var key in wanted) Leases[key] = new Lease { Owner = r, Until = Time.time + 2f };
                data.RequestAt = -1f;
            }
        }
    }
}
