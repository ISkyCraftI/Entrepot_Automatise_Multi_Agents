using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Entrepot.Amr;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Entrepot.Simulation
{
    /// <summary>Réglages d'une optimisation (saisis dans le menu).</summary>
    [Serializable]
    public sealed class ReglagesOptimisation
    {
        public int cartonsParHeureCible = 120;
        public int vitesse = 0;                 // 0 = max sans rendu
        public float dureeEssaiMinutes = 30f;    // temps simulé mesuré par essai (le stock pré-rempli masque les goulots sur un essai court)
        public float miseEnRouteSecondes = 120f;
        public int nbEssais = 30;
        public Objectif objectif = Objectif.SecuritePuisCout;
        public bool varierHumains = true, varierRobotsLignes = true, varierStrategies = true, varierVitesses = true;
        /// <summary>Le débit est atteint à partir de ce pourcentage de la cible (la mesure est bruitée).</summary>
        public float tolerance = 0.95f;
    }

    [Serializable]
    public sealed class Essai
    {
        public int numero;
        public string mouvement;        // ce qui a changé par rapport à la meilleure configuration du moment
        public SimConfig config;
        public SimResultat resultat;
        public bool interrompu;         // arrêté tôt : déjà moins sûr que le meilleur
        public bool cibleAtteinte;
    }

    /// <summary>
    /// Recherche locale itérée sur la configuration. Chaque essai recharge la scène de simulation avec la
    /// configuration candidate et la fait tourner pendant un temps simulé fixe.
    /// Critère lexicographique : moins d'accidents, puis moins de gravité, puis
    /// (Sécurité puis coût) cible atteinte au moindre coût — (Débit maximal) plus de cartons/h, puis moindre coût.
    /// </summary>
    public sealed class OptimizationRunner : MonoBehaviour
    {
        public static OptimizationRunner Instance { get; private set; }
        /// <summary>Résultat de la dernière optimisation (lu par le menu).</summary>
        public static OptimizationRunner Dernier { get; private set; }

        public ReglagesOptimisation Reglages { get; private set; }
        public readonly List<Essai> Essais = new List<Essai>();
        public Essai Meilleur { get; private set; }
        public string Statut { get; private set; } = "";
        public string DossierExport { get; private set; }
        public bool Termine { get; private set; }

        private bool _stop;
        private System.Random _rng;
        private readonly HashSet<string> _vus = new HashSet<string>();

        public static OptimizationRunner Lancer(SimConfig baseConfig, ReglagesOptimisation r)
        {
            if (Instance != null) Destroy(Instance.gameObject);
            if (Dernier != null && Dernier != Instance) Destroy(Dernier.gameObject);
            var go = new GameObject("Optimisation");
            DontDestroyOnLoad(go);
            var run = go.AddComponent<OptimizationRunner>();
            run.Reglages = r;
            Instance = Dernier = run;
            run.StartCoroutine(run.Run(baseConfig.Copie().Valider()));
            return run;
        }

        public void Arreter() => _stop = true;

        private IEnumerator Run(SimConfig depart)
        {
            var r = Reglages;
            _rng = new System.Random(depart.seed * 31 + 7);
            depart.cartonsParHeureCible = r.cartonsParHeureCible;
            SimSession.Mode = SimMode.Optimisation;
            SimSession.Objectif = r.objectif;
            SimSession.Vitesse = r.vitesse;

            var courant = new Essai { config = depart, mouvement = "départ" };
            yield return Evaluer(courant);
            Meilleur = courant;
            int sansProgres = 0;
            while (!_stop && Essais.Count < r.nbEssais)
            {
                // Voisins de la meilleure configuration, dans un ordre aléatoire ; on prend la première amélioration.
                // Cible atteinte : on essaie d'abord ce qui coûte moins (retirer des moyens). Sinon : d'abord ce qui ajoute du débit.
                // À coût égal (stratégies, vitesses), ordre aléatoire.
                float c0 = Meilleur.config.Cout;
                bool reduire = Meilleur.cibleAtteinte && r.objectif == Objectif.SecuritePuisCout;
                var voisins = Voisins(Meilleur.config).Where(v => !_vus.Contains(Cle(v.cfg)))
                                                      .Select(v => (v, cle: _rng.Next()))
                                                      .OrderBy(x => Math.Sign(x.v.cfg.Cout - c0) * (reduire ? 1 : -1))
                                                      .ThenBy(x => x.cle).Select(x => x.v).ToList();
                bool ameliore = false;
                foreach (var (cfg, mvt) in voisins)
                {
                    if (_stop || Essais.Count >= r.nbEssais) break;
                    var e = new Essai { config = cfg, mouvement = mvt };
                    yield return Evaluer(e);
                    if (Mieux(e, Meilleur)) { Meilleur = e; ameliore = true; break; }
                }
                if (ameliore) { sansProgres = 0; continue; }
                // Optimum local : on repart d'une perturbation (2 à 3 changements au hasard).
                if (++sansProgres > 3 || voisins.Count == 0 && sansProgres > 1) break;
                var p = Meilleur.config.Copie(); var noms = new List<string>();
                for (int k = 0; k < 2 + _rng.Next(2); k++)
                {
                    var vs = Voisins(p).ToList();
                    if (vs.Count == 0) break;
                    var (cfg, mvt) = vs[_rng.Next(vs.Count)];
                    p = cfg; noms.Add(mvt);
                }
                if (_vus.Contains(Cle(p)) || Essais.Count >= r.nbEssais) continue;
                var pe = new Essai { config = p, mouvement = "perturbation : " + string.Join(", ", noms) };
                yield return Evaluer(pe);
                if (Mieux(pe, Meilleur)) Meilleur = pe;
            }
            Exporter();
            Termine = true;
            Statut = $"Terminé : {Essais.Count} essais";
            SimSession.Reinitialiser();
            SimSession.Mode = SimMode.Manuel;
            Instance = null;
            // L'objet reste en vie (DontDestroyOnLoad) : le menu lit les résultats. Il est remplacé au prochain lancement.
            if (Application.CanStreamedLevelBeLoaded(SimSession.MenuScene)) SceneManager.LoadScene(SimSession.MenuScene);
        }

        private IEnumerator Evaluer(Essai e)
        {
            var r = Reglages;
            e.numero = Essais.Count + 1;
            e.config.nom = $"Essai {e.numero}";
            _vus.Add(Cle(e.config));
            SimSession.Config = e.config;
            SimSession.Vitesse = r.vitesse;
            var op = SceneManager.LoadSceneAsync(SimSession.SimScene);
            while (op != null && !op.isDone) yield return null;
            yield return null;
            var stats = SimStats.Instance;
            if (stats == null) { Statut = "Scène de simulation introuvable"; _stop = true; yield break; }
            stats.Warmup = r.miseEnRouteSecondes;
            float fin = r.miseEnRouteSecondes + r.dureeEssaiMinutes * 60f;
            while (!_stop && Time.timeSinceLevelLoad < fin)
            {
                Statut = $"Essai {e.numero}/{r.nbEssais} — {Time.timeSinceLevelLoad / fin:P0} — meilleur : {Resume(Meilleur)}";
                // Déjà plus d'accidents que le meilleur : inutile de continuer, cet essai ne peut pas gagner.
                if (Meilleur != null && AccidentRegistry.Total > Meilleur.resultat.accidents) { e.interrompu = true; break; }
                yield return null;
            }
            e.resultat = stats.Mesure();
            e.cibleAtteinte = e.resultat.cartonsParHeure >= r.tolerance * r.cartonsParHeureCible;
            Essais.Add(e);
            Debug.Log($"[Optimisation] essai {e.numero} ({e.mouvement}) : {Resume(e)}");
        }

        public static string Resume(Essai e) => e == null || e.resultat == null ? "—" :
            $"{e.resultat.cartonsParHeure:F0} cartons/h, {e.resultat.accidents} acc., coût {e.resultat.cout:F1}";

        /// <summary>a est-il meilleur que b ? (ordre lexicographique)</summary>
        public bool Mieux(Essai a, Essai b)
        {
            if (b == null || b.resultat == null) return true;
            var x = a.resultat; var y = b.resultat;
            if (x.accidents != y.accidents) return x.accidents < y.accidents;
            if (x.graviteTotale != y.graviteTotale) return x.graviteTotale < y.graviteTotale;
            if (Reglages.objectif == Objectif.DebitMaximal)
            {
                float tol = 0.02f * Mathf.Max(x.cartonsParHeure, y.cartonsParHeure);   // 2 % : bruit de mesure
                if (Mathf.Abs(x.cartonsParHeure - y.cartonsParHeure) > tol) return x.cartonsParHeure > y.cartonsParHeure;
                return x.cout < y.cout;
            }
            if (a.cibleAtteinte != b.cibleAtteinte) return a.cibleAtteinte;
            if (a.cibleAtteinte) return x.cout < y.cout || Mathf.Approximately(x.cout, y.cout) && x.cartonsParHeure > y.cartonsParHeure;
            return x.cartonsParHeure > y.cartonsParHeure + 1f || Mathf.Abs(x.cartonsParHeure - y.cartonsParHeure) <= 1f && x.cout < y.cout;
        }

        // ------------------------------------------------------------------ voisinage

        private IEnumerable<(SimConfig cfg, string mvt)> Voisins(SimConfig c)
        {
            var r = Reglages;
            var list = new List<(SimConfig, string)>();
            void Add(string mvt, Action<SimConfig> f)
            {
                var n = c.Copie(); f(n); n.Valider();
                if (Cle(n) != Cle(c)) list.Add((n, mvt));
            }
            if (r.varierHumains)
            {
                Add("+1 préparateur de cartons", n => n.preparateursCartons++);
                Add("−1 préparateur de cartons", n => { n.preparateursCartons--; n.lignesOuvertes = Mathf.Min(n.lignesOuvertes, Mathf.Max(1, n.preparateursCartons)); });
                Add("+1 préparateur d'étagères", n => n.preparateursEtageres++);
                Add("−1 préparateur d'étagères", n => n.preparateursEtageres--);
                Add("+1 préparateur de commandes", n => n.preparateursCommandes++);
                Add("−1 préparateur de commandes", n => n.preparateursCommandes--);
                Add(c.polyvalence ? "sans polyvalence" : "avec polyvalence", n => n.polyvalence = !n.polyvalence);
            }
            if (r.varierRobotsLignes)
            {
                Add("+1 robot", n => n.nbRobots++);
                Add("−1 robot", n => n.nbRobots--);
                Add("+1 ligne (et son préparateur)", n => { n.lignesOuvertes++; n.preparateursCartons = Mathf.Max(n.preparateursCartons, n.lignesOuvertes); });
                Add("−1 ligne", n => n.lignesOuvertes--);
            }
            if (r.varierStrategies)
            {
                foreach (RangementStrategy v in Enum.GetValues(typeof(RangementStrategy))) if (v != c.rangement) Add("rangement " + v, n => n.rangement = v);
                foreach (ExpeditionStrategy v in Enum.GetValues(typeof(ExpeditionStrategy))) if (v != c.expedition) Add("expédition " + v, n => n.expedition = v);
                foreach (PosteStrategy v in Enum.GetValues(typeof(PosteStrategy))) if (v != c.choixPoste) Add("poste " + v, n => n.choixPoste = v);
                foreach (RobotStrategy v in Enum.GetValues(typeof(RobotStrategy))) if (v != c.choixRobot) Add("robot " + v, n => n.choixRobot = v);
            }
            if (r.varierVitesses)
            {
                Add("robots +0,2 m/s", n => n.vitesseRobots = Mathf.Round((n.vitesseRobots + 0.2f) * 10f) / 10f);
                Add("robots −0,2 m/s", n => n.vitesseRobots = Mathf.Round((n.vitesseRobots - 0.2f) * 10f) / 10f);
                Add("tapis +0,1 m/s", n => n.vitesseTapis = Mathf.Round((n.vitesseTapis + 0.1f) * 10f) / 10f);
                Add("tapis −0,1 m/s", n => n.vitesseTapis = Mathf.Round((n.vitesseTapis - 0.1f) * 10f) / 10f);
            }
            return list;
        }

        private static string Cle(SimConfig c)
        {
            var n = c.Copie(); n.nom = "";
            return JsonUtility.ToJson(n);
        }

        // ------------------------------------------------------------------ export

        public void Exporter()
        {
            try
            {
                DossierExport = Path.Combine(SimConfig.Dossier, "Optimisations", DateTime.Now.ToString("yyyyMMdd_HHmmss"));
                Directory.CreateDirectory(DossierExport);
                var inv = CultureInfo.GetCultureInfo("fr-FR");   // séparateur « ; » et virgule décimale : s'ouvre directement dans Excel en français
                var sb = new StringBuilder();
                sb.AppendLine("essai;mouvement;interrompu;cible_atteinte;cartons_h;cartons_expedies;cartons_prepares;commandes_terminees;delai_moyen_s;accidents;gravite_totale;gravite_max;util_robots;util_humains;cout;" +
                              "prep_cartons;prep_etageres;prep_commandes;polyvalence;lignes;robots;vitesse_robots;vitesse_tapis;rangement;expedition;choix_poste;choix_robot;fenetre_mesure_s;distance_vide_m;distance_chargee_m;distance_retour_chargeur_m;distance_vide_par_carton_m;enchainer_missions;demande_non_plafonnee");
                foreach (var e in Essais)
                {
                    var x = e.resultat; var c = e.config;
                    sb.AppendLine(string.Join(";", new object[] {
                        e.numero, e.mouvement, e.interrompu, e.cibleAtteinte, x.cartonsParHeure.ToString("F1", inv), x.cartonsExpedies, x.cartonsPrepares,
                        x.commandesTerminees, x.delaiMoyenCommande.ToString("F0", inv), x.accidents, x.graviteTotale, x.graviteMax,
                        x.utilisationRobots.ToString("F2", inv), x.utilisationHumainsZone.ToString("F2", inv), x.cout.ToString("F1", inv),
                        c.preparateursCartons, c.preparateursEtageres, c.preparateursCommandes, c.polyvalence, c.lignesOuvertes, c.nbRobots,
                        c.vitesseRobots.ToString("F1", inv), c.vitesseTapis.ToString("F1", inv), c.rangement, c.expedition, c.choixPoste, c.choixRobot,
                        x.fenetreMesure.ToString("F3", inv), x.distanceVide.ToString("F3", inv), x.distanceChargee.ToString("F3", inv),
                        x.distanceRetourChargeur.ToString("F3", inv), x.distanceParCartonDefinie ? x.distanceVideParCarton.ToString("F3", inv) : "", c.enchainerMissions, c.demandeNonPlafonnee }));
                }
                File.WriteAllText(Path.Combine(DossierExport, "essais.csv"), sb.ToString(), new UTF8Encoding(true));
                File.WriteAllText(Path.Combine(DossierExport, "reglages.json"), JsonUtility.ToJson(Reglages, true));
                if (Meilleur != null)
                {
                    var best = Meilleur.config.Copie();
                    best.nom = $"Optimisation {DateTime.Now:yyyy-MM-dd HH:mm} — {Resume(Meilleur)}";
                    best.Enregistrer(Path.Combine(DossierExport, "meilleure_config.json"));
                }
                Debug.Log("[Optimisation] export : " + DossierExport);
            }
            catch (Exception ex) { Debug.LogException(ex); }
        }
    }
}
