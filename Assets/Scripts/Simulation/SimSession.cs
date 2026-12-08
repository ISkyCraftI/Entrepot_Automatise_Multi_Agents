using UnityEngine;

namespace Entrepot.Simulation
{
    public enum SimMode { Manuel, Optimisation }

    /// <summary>
    /// État partagé entre le menu et la scène de simulation : configuration choisie, mode, vitesse.
    /// Si on lance directement la scène Main (sans menu), <see cref="Config"/> est null : les valeurs de l'inspecteur servent.
    /// </summary>
    public static class SimSession
    {
        public static SimConfig Config;
        public static SimMode Mode = SimMode.Manuel;
        /// <summary>Objectif de l'optimisation en cours (Débit maximal : la demande n'est jamais limitante).</summary>
        public static Objectif Objectif = Objectif.SecuritePuisCout;
        /// <summary>Facteur d'accélération (1, 2, 5, 10…). 0 = au plus vite, sans rendu.</summary>
        public static int Vitesse = 1;
        public static bool SansRendu => Vitesse == 0;

        public const string MenuScene = "Menu";
        public const string SimScene = "Main";

        /// <summary>Pas de temps simulé en mode « Max (sans rendu) ».</summary>
        public const float PasMax = 0.1f;

        /// <summary>
        /// Applique la vitesse.
        /// <list type="bullet">
        /// <item>Optimisation et mode Max : pas de temps simulé FIXE par image (<see cref="Time.captureDeltaTime"/>).
        /// Deux essais identiques donnent le même résultat, quelle que soit la vitesse de la machine.</item>
        /// <item>Manuel ×k : <see cref="Time.timeScale"/> = k, pas limité à 0,2 s. Si la machine ne suit pas,
        /// la vitesse réelle est plus basse que ×k (le HUD affiche la vitesse réelle).</item>
        /// </list>
        /// </summary>
        public static void AppliquerVitesse()
        {
            Time.timeScale = 1f;
            Time.captureDeltaTime = 0f;
            Time.maximumDeltaTime = 1f / 3f;
            Application.targetFrameRate = -1;
            if (Vitesse <= 0) { QualitySettings.vSyncCount = 0; Time.captureDeltaTime = PasMax; }
            else if (Vitesse == 1) { }
            else if (Mode == SimMode.Optimisation) { QualitySettings.vSyncCount = 0; Application.targetFrameRate = 60; Time.captureDeltaTime = Mathf.Min(0.2f, Vitesse / 60f); }
            else { Time.maximumDeltaTime = 0.2f; Time.timeScale = Vitesse; }
        }

        public static void Reinitialiser()
        {
            Time.captureDeltaTime = 0f;
            Time.timeScale = 1f;
            Time.maximumDeltaTime = 1f / 3f;
            Application.targetFrameRate = -1;
        }
    }
}
