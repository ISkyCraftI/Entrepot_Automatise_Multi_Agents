using System;
using System.IO;
using System.Linq;
using Entrepot.Simulation;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Entrepot.UI
{
    /// <summary>
    /// Menu de début de jeu (IMGUI) : lancer en manuel (paramètres, import / export de configuration),
    /// lancer l'optimisation (cible, vitesse, essais, export), résultats, quitter.
    /// </summary>
    public sealed class MenuUI : MonoBehaviour
    {
        private enum Onglet { Accueil, Manuel, Optimisation, Resultats }

        private Onglet _onglet;
        private SimConfig _cfg;
        private readonly ReglagesOptimisation _opt = new ReglagesOptimisation();
        private int _vitesseManuel = 1;
        private string _nomExport = "ma_config";
        private string _cheminImport = "";
        private string _message = "";
        private Vector2 _scroll, _scrollRes;
        private GUIStyle _titre, _rich, _gros;

        private static readonly int[] Vitesses = { 1, 2, 5, 10, 0 };
        private static readonly string[] VitessesLabels = { "×1", "×2", "×5", "×10", "Max (sans rendu)" };

        private void Awake()
        {
            SimSession.Reinitialiser();
            _cfg = (SimSession.Config ?? new SimConfig()).Copie().Valider();
            _opt.cartonsParHeureCible = _cfg.cartonsParHeureCible;
            if (OptimizationRunner.Dernier != null && OptimizationRunner.Dernier.Termine) _onglet = Onglet.Resultats;
        }

        private void OnGUI()
        {
            float scale = Mathf.Max(0.75f, Screen.height / 800f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            float w = Screen.width / scale, h = Screen.height / scale;
            _titre ??= new GUIStyle(GUI.skin.label) { fontSize = 30, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            _rich ??= new GUIStyle(GUI.skin.label) { richText = true, wordWrap = true };
            _gros ??= new GUIStyle(GUI.skin.button) { fontSize = 18 };

            GUILayout.BeginArea(new Rect(w * 0.5f - 380, 20, 760, h - 40));
            GUILayout.Label("Entrepôt automatisé — simulation multi-agents", _titre, GUILayout.Height(50));
            if (_onglet != Onglet.Accueil)
            {
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("← Accueil", GUILayout.Width(110))) _onglet = Onglet.Accueil;
                GUILayout.FlexibleSpace();
                if (_onglet != Onglet.Manuel && GUILayout.Button("Paramètres", GUILayout.Width(110))) _onglet = Onglet.Manuel;
                if (_onglet != Onglet.Optimisation && GUILayout.Button("Optimisation", GUILayout.Width(110))) _onglet = Onglet.Optimisation;
                if (OptimizationRunner.Dernier != null && _onglet != Onglet.Resultats && GUILayout.Button("Résultats", GUILayout.Width(110))) _onglet = Onglet.Resultats;
                GUILayout.EndHorizontal();
            }
            switch (_onglet)
            {
                case Onglet.Accueil: Accueil(); break;
                case Onglet.Manuel: Manuel(); break;
                case Onglet.Optimisation: Optimisation(); break;
                case Onglet.Resultats: Resultats(); break;
            }
            if (!string.IsNullOrEmpty(_message)) GUILayout.Label(_message, _rich);
            GUILayout.EndArea();
        }

        // ------------------------------------------------------------------ accueil

        private void Accueil()
        {
            GUILayout.Space(30);
            GUILayout.Label($"Configuration courante : <b>{_cfg.nom}</b> — {_cfg.TotalHumains} humains " +
                            $"({_cfg.preparateursCartons} cartons / {_cfg.preparateursEtageres} étagères / {_cfg.preparateursCommandes} commandes), " +
                            $"{_cfg.lignesOuvertes} lignes, {_cfg.nbRobots} robots, cible {_cfg.cartonsParHeureCible} cartons/h", _rich);
            GUILayout.Space(20);
            if (GUILayout.Button("Lancer en manuel", _gros, GUILayout.Height(60))) _onglet = Onglet.Manuel;
            GUILayout.Space(10);
            if (GUILayout.Button("Lancer l'optimisation", _gros, GUILayout.Height(60))) _onglet = Onglet.Optimisation;
            GUILayout.Space(10);
            if (OptimizationRunner.Dernier != null && GUILayout.Button("Résultats de la dernière optimisation", _gros, GUILayout.Height(44))) _onglet = Onglet.Resultats;
            GUILayout.Space(10);
            if (GUILayout.Button("Quitter", _gros, GUILayout.Height(44)))
            {
#if UNITY_EDITOR
                UnityEditor.EditorApplication.isPlaying = false;
#else
                Application.Quit();
#endif
            }
        }

        // ------------------------------------------------------------------ manuel : paramètres

        private void Manuel()
        {
            _scroll = GUILayout.BeginScrollView(_scroll, GUILayout.ExpandHeight(true));
            EditeurConfig(_cfg);
            GUILayout.EndScrollView();
            ImportExport();
            GUILayout.BeginHorizontal();
            GUILayout.Label("Vitesse :", GUILayout.Width(70));
            int idx = Array.IndexOf(Vitesses, _vitesseManuel);
            idx = GUILayout.Toolbar(Mathf.Max(0, idx), VitessesLabels);
            _vitesseManuel = Vitesses[idx];
            GUILayout.EndHorizontal();
            if (GUILayout.Button("▶ Lancer la simulation", _gros, GUILayout.Height(48)))
            {
                SimSession.Config = _cfg.Copie().Valider();
                SimSession.Mode = SimMode.Manuel;
                SimSession.Vitesse = _vitesseManuel;
                SceneManager.LoadScene(SimSession.SimScene);
            }
        }

        private void EditeurConfig(SimConfig c)
        {
            Section("Humains");
            Int("Préparateurs de cartons (postes)", ref c.preparateursCartons, 0, 8);
            Int("Préparateurs d'étagères (carrousel)", ref c.preparateursEtageres, 0, 30);
            Int("Préparateurs de commandes (comptoirs)", ref c.preparateursCommandes, 0, 20);
            GUILayout.Label($"   Total : <b>{c.TotalHumains}</b> humains", _rich);
            c.polyvalence = GUILayout.Toggle(c.polyvalence, " Polyvalence (rôle secondaire = l'autre zone)");
            Float("Vitesse de marche (m/s)", ref c.vitesseHumains, 0.5f, 2f, 0.1f);

            Section("Postes de préparation");
            Int("Lignes ouvertes", ref c.lignesOuvertes, 1, 4);
            GUILayout.Label($"   Lignes réellement ouvertes : {Mathf.Min(c.lignesOuvertes, c.preparateursCartons)} (une ligne a besoin d'un préparateur ; 2 sur une ligne : prélèvement × 0,6)", _rich);
            Int("Durée de prélèvement (s / article)", ref c.dureePrelevement, 1, 20);
            Int("Articles par carton", ref c.articlesParCarton, 1, 12);
            Float("Vitesse des tapis (m/s, ligne principale)", ref c.vitesseTapis, 0.1f, 2f, 0.1f);
            Choix("Choix du poste pour un bac", ref c.choixPoste);

            Section("Robots et étagères");
            Int("Robots-tortues", ref c.nbRobots, 0, 20);
            Float("Vitesse des robots (m/s)", ref c.vitesseRobots, 0.2f, 2f, 0.1f);
            Float("Consommation batterie (% / m)", ref c.consoBatterieParMetre, 0f, 2f, 0.05f);
            Choix("Choix du robot", ref c.choixRobot);
            Choix("Coordination des passages", ref c.circulation);
            c.choixConjointExpedition = GUILayout.Toggle(c.choixConjointExpedition, " Choix conjoint étagère et robot pour l'expédition");
            c.enchainerMissions = GUILayout.Toggle(c.enchainerMissions, " Enchaîner les missions si la batterie le permet");
            c.recalculTrajetSiBloque = GUILayout.Toggle(c.recalculTrajetSiBloque, " Recalculer le trajet après huit secondes sans progression");
            c.securiteRobots = GUILayout.Toggle(c.securiteRobots, " Sécurité robots (ralentit / s'arrête devant un humain)");
            Int("Étagères mobiles", ref c.nbEtageres, 1, 80);
            Int("Dont pleines au départ (« faites la veille »)", ref c.etageresPreRemplies, 0, c.nbEtageres);
            Choix("Rangement dans les étagères", ref c.rangement);

            Section("Comptoirs et commandes");
            Int("Comptoirs de rendu", ref c.nbComptoirs, 1, 6);
            Int("Étagères devant chaque comptoir", ref c.nbEtageresParComptoir, 1, 6);
            Choix("Expédition", ref c.expedition);
            Int("Cible (cartons expédiés / h)", ref c.cartonsParHeureCible, 1, 5000, 10);
            Int("Produits par commande (min)", ref c.produitsParCommandeMin, 1, 6);
            Int("Produits par commande (max)", ref c.produitsParCommandeMax, c.produitsParCommandeMin, 6);
            GUILayout.Label($"   → une commande toutes les {c.IntervalleCommandes:F0} s", _rich);

            Section("Implantation");
            Float("Distance étagère – tapis (m)", ref c.distanceEtagereTapis, 0.8f, 3f, 0.1f);
            Float("Pas entre places de chargement (m)", ref c.pasChargement, 1.2f, 3f, 0.05f);
            Int("Graine aléatoire", ref c.seed, 0, 99999);
            GUILayout.BeginHorizontal();
            GUILayout.Label("Nom", GUILayout.Width(300));
            c.nom = GUILayout.TextField(c.nom);
            GUILayout.EndHorizontal();
            c.Valider();
        }

        private void ImportExport()
        {
            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.BeginHorizontal();
            GUILayout.Label("Exporter sous", GUILayout.Width(100));
            _nomExport = GUILayout.TextField(_nomExport);
            if (GUILayout.Button("Exporter", GUILayout.Width(90)))
            {
                var path = Path.Combine(SimConfig.Dossier, Sanitize(_nomExport) + ".json");
                try { _cfg.Enregistrer(path); _message = "Configuration enregistrée : " + path; }
                catch (Exception e) { _message = "<color=red>Export impossible : " + e.Message + "</color>"; }
            }
            if (GUILayout.Button("Par défaut", GUILayout.Width(90))) { _cfg = new SimConfig(); _message = "Configuration optimisée rechargée."; }
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label("Importer", GUILayout.Width(100));
            _cheminImport = GUILayout.TextField(_cheminImport);
#if UNITY_EDITOR
            if (GUILayout.Button("Parcourir…", GUILayout.Width(90)))
            {
                Directory.CreateDirectory(SimConfig.Dossier);
                var p = UnityEditor.EditorUtility.OpenFilePanel("Importer une configuration", SimConfig.Dossier, "json");
                if (!string.IsNullOrEmpty(p)) { _cheminImport = p; Importer(p); }
            }
#endif
            if (GUILayout.Button("Charger", GUILayout.Width(90))) Importer(_cheminImport);
            GUILayout.EndHorizontal();
            if (Directory.Exists(SimConfig.Dossier))
            {
                var files = Directory.GetFiles(SimConfig.Dossier, "*.json", SearchOption.AllDirectories)
                                     .Where(f => !f.EndsWith("reglages.json")).OrderByDescending(File.GetLastWriteTime).Take(6).ToArray();
                if (files.Length > 0)
                {
                    GUILayout.BeginHorizontal();
                    GUILayout.Label("Récents :", GUILayout.Width(100));
                    foreach (var f in files)
                        if (GUILayout.Button(Path.GetFileNameWithoutExtension(f) == "meilleure_config" ? Path.GetFileName(Path.GetDirectoryName(f)) : Path.GetFileNameWithoutExtension(f)))
                            Importer(f);
                    GUILayout.EndHorizontal();
                }
            }
            GUILayout.EndVertical();
        }

        private void Importer(string path)
        {
            try
            {
                if (!Path.IsPathRooted(path)) path = Path.Combine(SimConfig.Dossier, path.EndsWith(".json") ? path : path + ".json");
                _cfg = SimConfig.Charger(path);
                _message = "Configuration importée : " + _cfg.nom;
            }
            catch (Exception e) { _message = "<color=red>Import impossible : " + e.Message + "</color>"; }
        }

        private static string Sanitize(string s)
        {
            foreach (var ch in Path.GetInvalidFileNameChars()) s = s.Replace(ch, '_');
            return string.IsNullOrWhiteSpace(s) ? "config" : s;
        }

        // ------------------------------------------------------------------ optimisation

        private void Optimisation()
        {
            var r = _opt;
            _scroll = GUILayout.BeginScrollView(_scroll, GUILayout.ExpandHeight(true));
            GUILayout.Label("La recherche part de la configuration courante (onglet Paramètres) et essaie des changements un par un. " +
                            "Chaque essai simule la journée en accéléré pendant la durée choisie.", _rich);
            Section("Objectif");
            Int("Cible (cartons expédiés aux comptoirs / h)", ref r.cartonsParHeureCible, 1, 5000, 10);
            int o = GUILayout.Toolbar((int)r.objectif, new[] { "Peu d'accidents, puis cible au moindre coût", "Débit maximal" });
            r.objectif = (Objectif)o;
            Section("Ce qu'on fait varier");
            r.varierHumains = GUILayout.Toggle(r.varierHumains, " Humains par poste (et polyvalence)");
            r.varierRobotsLignes = GUILayout.Toggle(r.varierRobotsLignes, " Robots et lignes ouvertes");
            r.varierStrategies = GUILayout.Toggle(r.varierStrategies, " Stratégies (rangement, expédition, choix du poste, choix du robot)");
            r.varierVitesses = GUILayout.Toggle(r.varierVitesses, " Vitesses (robots, tapis)");
            Section("Calcul");
            GUILayout.BeginHorizontal();
            GUILayout.Label("Vitesse :", GUILayout.Width(70));
            int idx = Mathf.Max(0, Array.IndexOf(Vitesses, r.vitesse));
            r.vitesse = Vitesses[GUILayout.Toolbar(idx, VitessesLabels)];
            GUILayout.EndHorizontal();
            Float("Durée mesurée par essai (min simulées)", ref r.dureeEssaiMinutes, 2f, 60f, 1f);
            Float("Mise en route non mesurée (s simulées)", ref r.miseEnRouteSecondes, 0f, 600f, 30f);
            Int("Nombre d'essais maximum", ref r.nbEssais, 2, 300, 5);
            float perTrial = (r.miseEnRouteSecondes + r.dureeEssaiMinutes * 60f);
            string est = r.vitesse > 0 ? $"≈ {perTrial / r.vitesse * r.nbEssais / 60f:F0} min réelles au plus" : "dépend de la machine (souvent ×15 à ×40)";
            GUILayout.Label($"   Temps estimé : {est}. Échap pendant le calcul : arrêt et export des essais déjà faits.", _rich);
            GUILayout.Label($"   Coût = humains + 0,6 × robots + 0,3 × lignes ouvertes (configuration courante : {_cfg.Cout:F1}).", _rich);
            GUILayout.EndScrollView();
            if (GUILayout.Button("▶ Lancer l'optimisation", _gros, GUILayout.Height(48)))
            {
                _cfg.cartonsParHeureCible = r.cartonsParHeureCible;
                OptimizationRunner.Lancer(_cfg, JsonUtility.FromJson<ReglagesOptimisation>(JsonUtility.ToJson(r)));
            }
        }

        // ------------------------------------------------------------------ résultats

        private void Resultats()
        {
            var run = OptimizationRunner.Dernier;
            if (run == null) { GUILayout.Label("Aucune optimisation."); return; }
            GUILayout.Label($"<b>{run.Essais.Count}</b> essais — objectif : {(run.Reglages.objectif == Objectif.DebitMaximal ? "débit maximal" : $"peu d'accidents, puis {run.Reglages.cartonsParHeureCible} cartons/h au moindre coût")}", _rich);
            if (run.Meilleur != null)
            {
                var b = run.Meilleur; var c = b.config;
                GUILayout.Label($"<b>Meilleure configuration</b> (essai {b.numero}) : {OptimizationRunner.Resume(b)}{(b.cibleAtteinte ? " — <color=lime>cible atteinte</color>" : " — <color=orange>cible non atteinte</color>")}\n" +
                                $"   humains {c.TotalHumains} = {c.preparateursCartons} cartons / {c.preparateursEtageres} étagères / {c.preparateursCommandes} commandes{(c.polyvalence ? ", polyvalents" : "")}\n" +
                                $"   {c.lignesOuvertes} lignes, {c.nbRobots} robots à {c.vitesseRobots:F1} m/s, tapis {c.vitesseTapis:F1} m/s\n" +
                                $"   rangement {c.rangement}, expédition {c.expedition}, poste {c.choixPoste}, robot {c.choixRobot}", _rich);
            }
            if (!string.IsNullOrEmpty(run.DossierExport)) GUILayout.Label("Export : " + run.DossierExport, _rich);
            GUILayout.BeginHorizontal();
            if (run.Meilleur != null && GUILayout.Button("Utiliser la meilleure", GUILayout.Height(32))) { _cfg = run.Meilleur.config.Copie(); _cfg.nom = "Meilleure de l'optimisation"; _onglet = Onglet.Manuel; }
            if (GUILayout.Button("Ré-exporter", GUILayout.Height(32))) { run.Exporter(); _message = "Exporté : " + run.DossierExport; }
            if (!string.IsNullOrEmpty(run.DossierExport) && GUILayout.Button("Ouvrir le dossier", GUILayout.Height(32))) Application.OpenURL("file:///" + run.DossierExport.Replace('\\', '/'));
            GUILayout.EndHorizontal();
            _scrollRes = GUILayout.BeginScrollView(_scrollRes, GUI.skin.box, GUILayout.ExpandHeight(true));
            GUILayout.Label("<b>n°   cartons/h   acc.   coût   humains   lignes   robots   changement</b>", _rich);
            foreach (var e in run.Essais)
            {
                var x = e.resultat; var c = e.config;
                string col = e == run.Meilleur ? "lime" : e.interrompu ? "grey" : "white";
                GUILayout.Label($"<color={col}>{e.numero,3}   {x.cartonsParHeure,8:F0}   {x.accidents,4}   {x.cout,5:F1}   {c.preparateursCartons}/{c.preparateursEtageres}/{c.preparateursCommandes}   {c.lignesOuvertes}   {c.nbRobots}   {e.mouvement}{(e.interrompu ? " (arrêté tôt)" : "")}</color>", _rich);
            }
            GUILayout.EndScrollView();
        }

        // ------------------------------------------------------------------ champs

        private void Section(string t) { GUILayout.Space(8); GUILayout.Label($"<b><size=15>{t}</size></b>", _rich); }

        private void Int(string label, ref int v, int min, int max, int step = 1)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(330));
            if (GUILayout.Button("−", GUILayout.Width(28))) v -= step;
            var s = GUILayout.TextField(v.ToString(), GUILayout.Width(70));
            if (int.TryParse(s, out var p)) v = p;
            if (GUILayout.Button("+", GUILayout.Width(28))) v += step;
            GUILayout.EndHorizontal();
            v = Mathf.Clamp(v, min, max);
        }

        private void Float(string label, ref float v, float min, float max, float step)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(330));
            if (GUILayout.Button("−", GUILayout.Width(28))) v -= step;
            GUILayout.Label(v.ToString("0.##"), GUILayout.Width(50));
            v = GUILayout.HorizontalSlider(v, min, max, GUILayout.Width(160));
            if (GUILayout.Button("+", GUILayout.Width(28))) v += step;
            GUILayout.EndHorizontal();
            v = Mathf.Clamp(Mathf.Round(v / step) * step, min, max);
        }

        private void Choix<T>(string label, ref T v) where T : struct, System.Enum
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(330));
            var names = System.Enum.GetNames(typeof(T));
            int i = Array.IndexOf(names, v.ToString());
            int n = GUILayout.Toolbar(i, names);
            v = (T)System.Enum.Parse(typeof(T), names[n]);
            GUILayout.EndHorizontal();
        }
    }
}
