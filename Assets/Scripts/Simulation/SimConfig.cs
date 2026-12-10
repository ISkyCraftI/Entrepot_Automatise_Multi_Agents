using System;
using System.IO;
using UnityEngine;

namespace Entrepot.Simulation
{
    /// <summary>Où l'opérateur range un carton : quelle étagère de chargement il sert en premier.</summary>
    public enum RangementStrategy { PlusRemplieDAbord, PlusProche, Equilibre }
    /// <summary>Au comptoir : un carton par produit commandé, ou on sert sur place toutes les commandes que l'étagère peut satisfaire.</summary>
    public enum ExpeditionStrategy { UnCartonParProduit, LotParEtagere }
    /// <summary>À quel poste de préparation envoyer un bac.</summary>
    public enum PosteStrategy { MoinsCharge, Tourniquet }
    /// <summary>Quel robot reçoit une mission.</summary>
    public enum RobotStrategy { PlusProche, MeilleureBatterie, TrajetNavMesh }
    /// <summary>Plan factoriel : priorité (1), dégagement (2), réservation (4).</summary>
    [Flags]
    public enum TrafficStrategy { Reference = 0, Priorite = 1, Degagement = 2, PrioriteDegagement = 3,
        Reservation = 4, PrioriteReservation = 5, DegagementReservation = 6, Tous = 7 }
    public enum Objectif { SecuritePuisCout, DebitMaximal }

    /// <summary>
    /// Tous les paramètres d'une simulation. Sérialisable en JSON (import/export depuis le menu).
    /// Les valeurs par défaut sont la configuration retenue sur la branche d'optimisation.
    /// </summary>
    [Serializable]
    public sealed class SimConfig
    {
        public string nom = "Comportements 300 — regroupement, recharge 30 %";

        [Header("Humains")]
        public int preparateursCartons = 3;     // postes de préparation (mezzanine)
        public int preparateursEtageres = 4;    // carrousel → étagères
        public int preparateursCommandes = 2;   // comptoirs de rendu
        [Tooltip("Les préparateurs d'étagères et de commandes prennent l'autre rôle quand le leur n'a pas de travail.")]
        public bool polyvalence = true;
        public float vitesseHumains = 1.3f;
        public int TotalHumains => preparateursCartons + preparateursEtageres + preparateursCommandes;

        [Header("Lignes de préparation")]
        [Range(1, 4)] public int lignesOuvertes = 3;
        public int dureePrelevement = 3;         // s par article (arrondi)
        public int articlesParCarton = 4;

        [Header("Robots et étagères")]
        public int nbRobots = 6;
        public bool enchainerMissions = true;
        [Range(30f, 100f)] public float repriseApresCharge = 30f;
        /// <summary>Recalculer le trajet après huit secondes sans progression, hors arrêt de sécurité.</summary>
        public bool recalculTrajetSiBloque = false;
        public TrafficStrategy circulation = TrafficStrategy.Reference;
        /// <summary>Essais comparatifs : ne pas réduire la demande quand la file est pleine.</summary>
        public bool demandeNonPlafonnee = true;
        public float vitesseRobots = 1.0f;
        public float consoBatterieParMetre = 0.2f;
        public int nbEtageres = 22;
        [Tooltip("Étagères déjà pleines au démarrage (remplies la veille).")]
        public int etageresPreRemplies = 8;

        [Header("Implantation")]
        public int nbComptoirs = 2;
        public int nbEtageresParComptoir = 3;
        public float distanceEtagereTapis = 1.2f;
        public float pasChargement = 1.35f;

        [Header("Convoyeurs")]
        public float vitesseTapis = 0.5f;

        [Header("Commandes")]
        [Tooltip("Débit visé : cartons expédiés aux comptoirs par heure. Fixe aussi la cadence d'arrivée des commandes.")]
        public int cartonsParHeureCible = 300;
        public int produitsParCommandeMin = 1;
        public int produitsParCommandeMax = 2;

        [Header("Stratégies")]
        public RangementStrategy rangement = RangementStrategy.PlusRemplieDAbord;
        public ExpeditionStrategy expedition = ExpeditionStrategy.LotParEtagere;
        public PosteStrategy choixPoste = PosteStrategy.MoinsCharge;
        public RobotStrategy choixRobot = RobotStrategy.PlusProche;
        /// <summary>À l'expédition, choisir ensemble l'étagère et le robot selon le trajet complet.</summary>
        public bool choixConjointExpedition = true;
        /// <summary>Affecter un opérateur d'expédition seulement après la dépose physique de l'étagère.</summary>
        public bool operateursApresArrivee = false;

        [Header("Sécurité")]
        public bool securiteRobots = true;

        public int seed = 37;

        /// <summary>Coût de la configuration (pour l'optimisation) : un humain = 1, un robot = 0,6, une ligne ouverte = 0,3.</summary>
        public float Cout => TotalHumains + 0.6f * nbRobots + 0.3f * lignesOuvertes;

        /// <summary>Corrige les valeurs incohérentes (bornes, lignes ≤ préparateurs de cartons…).</summary>
        public SimConfig Valider()
        {
            preparateursCartons = Mathf.Clamp(preparateursCartons, 0, 8);
            preparateursEtageres = Mathf.Clamp(preparateursEtageres, 0, 30);
            preparateursCommandes = Mathf.Clamp(preparateursCommandes, 0, 20);
            lignesOuvertes = Mathf.Clamp(lignesOuvertes, 1, 4);
            nbRobots = Mathf.Clamp(nbRobots, 0, 20);
            repriseApresCharge = Mathf.Clamp(repriseApresCharge, 30f, 100f);
            nbEtageres = Mathf.Clamp(nbEtageres, 1, 80);
            etageresPreRemplies = Mathf.Clamp(etageresPreRemplies, 0, nbEtageres);
            nbComptoirs = Mathf.Clamp(nbComptoirs, 1, 6);
            nbEtageresParComptoir = Mathf.Clamp(nbEtageresParComptoir, 1, 6);
            distanceEtagereTapis = Mathf.Clamp(distanceEtagereTapis, 0.8f, 3f);
            pasChargement = Mathf.Clamp(pasChargement, 1.2f, 3f);
            vitesseTapis = Mathf.Clamp(vitesseTapis, 0.1f, 2f);
            vitesseRobots = Mathf.Clamp(vitesseRobots, 0.2f, 2f);
            vitesseHumains = Mathf.Clamp(vitesseHumains, 0.5f, 2f);
            produitsParCommandeMin = Mathf.Clamp(produitsParCommandeMin, 1, 6);
            produitsParCommandeMax = Mathf.Clamp(produitsParCommandeMax, produitsParCommandeMin, 6);
            cartonsParHeureCible = Mathf.Clamp(cartonsParHeureCible, 1, 5000);
            articlesParCarton = Mathf.Clamp(articlesParCarton, 1, 12);
            dureePrelevement = Mathf.Clamp(dureePrelevement, 1, 20);
            return this;
        }

        /// <summary>Intervalle entre deux commandes (s) pour tenir le débit visé.</summary>
        public float IntervalleCommandes => 3600f / Mathf.Max(1f, cartonsParHeureCible / ((produitsParCommandeMin + produitsParCommandeMax) / 2f));

        public SimConfig Copie() => JsonUtility.FromJson<SimConfig>(JsonUtility.ToJson(this));
        public string ToJson() => JsonUtility.ToJson(this, true);
        public static SimConfig FromJson(string json) => JsonUtility.FromJson<SimConfig>(json).Valider();

        public void Enregistrer(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
            File.WriteAllText(path, ToJson());
        }

        public static SimConfig Charger(string path) => FromJson(File.ReadAllText(path));

        /// <summary>Dossier des configurations et exports (à côté du projet en éditeur, sinon dans les données de l'application).</summary>
        public static string Dossier =>
            Application.isEditor ? Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Configs"))
                                 : Path.Combine(Application.persistentDataPath, "Configs");
    }
}
