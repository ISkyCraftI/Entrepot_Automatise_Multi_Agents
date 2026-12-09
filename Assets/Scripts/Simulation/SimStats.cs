using System;
using System.Linq;
using Entrepot.Amr;
using Entrepot.Convoyage;
using Entrepot.Site;
using UnityEngine;

namespace Entrepot.Simulation
{
    /// <summary>Indicateurs d'une simulation (un essai d'optimisation ou une partie manuelle).</summary>
    [Serializable]
    public sealed class SimResultat
    {
        public float dureeSimulee;        // s depuis le lancement
        public float fenetreMesure;       // s mesurées après la mise en route
        public int cartonsExpedies;       // aux comptoirs, dans la fenêtre
        public float cartonsParHeure;     // dans la fenêtre
        public int cartonsPrepares;       // aux postes, depuis le début
        public int commandesCreees, commandesTerminees;
        public float delaiMoyenCommande;  // s
        public int accidents, graviteTotale, graviteMax;
        public float utilisationRobots, utilisationHumainsZone;   // 0..1
        public float cout;
        public float distanceVide, distanceChargee, distanceRetourChargeur; // m, même fenêtre que le débit
        public bool distanceParCartonDefinie;
        public float distanceVideParCarton; // m/carton ; lire seulement si distanceParCartonDefinie
    }

    /// <summary>
    /// Mesure les indicateurs. Le débit est compté après une période de mise en route (<see cref="Warmup"/>) :
    /// au début, les étagères et les tapis sont pré-remplis, ce qui fausserait la mesure.
    /// </summary>
    public sealed class SimStats : MonoBehaviour
    {
        public static SimStats Instance { get; private set; }

        /// <summary>Durée de mise en route (s simulées) avant de compter le débit.</summary>
        public float Warmup = 120f;

        private float _warmupAt = -1f;
        private int _shippedAtWarmup;
        private float _emptyAtWarmup, _loadedAtWarmup, _returnAtWarmup;
        private SiteGenerator _site;

        public float T => Time.timeSinceLevelLoad;
        public bool WarmedUp => _warmupAt >= 0f;

        private void Awake() { Instance = this; _site = GetComponent<SiteGenerator>(); }
        private void OnDestroy() { if (Instance == this) Instance = null; }

        // Après les Update des tortues : instant de référence cohérent avec leurs compteurs.
        private void LateUpdate()
        {
            if (_warmupAt < 0f && T >= Warmup)
            {
                _warmupAt = T; _shippedAtWarmup = Shipped();
                var s = Scheduler.Instance;
                if (s != null)
                {
                    _emptyAtWarmup = s.Robots.Sum(x => x.EmptyDistanceTravelled);
                    _loadedAtWarmup = s.Robots.Sum(x => x.LoadedDistanceTravelled);
                    _returnAtWarmup = s.Robots.Sum(x => x.ReturnDistanceTravelled);
                }
            }
        }

        public static int Shipped()
        {
            var s = Scheduler.Instance;
            return s == null ? 0 : s.Counters.Sum(c => c.CartonsShipped);
        }

        public SimResultat Mesure()
        {
            var s = Scheduler.Instance;
            var r = new SimResultat { dureeSimulee = T };
            float from = WarmedUp ? _warmupAt : 0f;
            r.fenetreMesure = T - from;
            r.cartonsExpedies = Shipped() - (WarmedUp ? _shippedAtWarmup : 0);
            r.cartonsParHeure = r.fenetreMesure > 1f ? r.cartonsExpedies * 3600f / r.fenetreMesure : 0f;
            r.cartonsPrepares = ConveyorNetwork.Instance != null ? ConveyorNetwork.Instance.CartonsPrepared : 0;
            if (s != null)
            {
                r.distanceVide = s.Robots.Sum(x => x.EmptyDistanceTravelled) - (WarmedUp ? _emptyAtWarmup : 0f);
                r.distanceChargee = s.Robots.Sum(x => x.LoadedDistanceTravelled) - (WarmedUp ? _loadedAtWarmup : 0f);
                r.distanceRetourChargeur = s.Robots.Sum(x => x.ReturnDistanceTravelled) - (WarmedUp ? _returnAtWarmup : 0f);
                r.distanceParCartonDefinie = r.cartonsExpedies > 0;
                r.distanceVideParCarton = r.distanceParCartonDefinie ? r.distanceVide / r.cartonsExpedies : 0f;
                r.commandesCreees = s.OrdersCreated;
                r.commandesTerminees = s.OrdersDone;
                r.delaiMoyenCommande = s.AverageLeadTime;
                if (s.Robots.Count > 0 && T > 0f) r.utilisationRobots = s.Robots.Sum(x => x.BusyTime) / (s.Robots.Count * T);
                if (s.Operators.Count > 0 && T > 0f) r.utilisationHumainsZone = s.Operators.Sum(x => x.BusyTime) / (s.Operators.Count * T);
            }
            r.accidents = AccidentRegistry.Total;
            r.graviteTotale = AccidentRegistry.GravityTotal;
            r.graviteMax = AccidentRegistry.GravityMax;
            r.cout = _site != null && _site.Config != null ? _site.Config.Cout : 0f;
            return r;
        }
    }
}
