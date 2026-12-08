using System.Collections.Generic;
using Entrepot.Site;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace Entrepot.Simulation
{
    /// <summary>
    /// Barre du haut pendant la simulation : vitesse (×1, ×2, ×5, ×10, Max sans rendu), temps simulé,
    /// débit mesuré contre la cible, accidents, coût. Échap : retour au menu (ou arrêt de l'optimisation).
    /// </summary>
    public sealed class SimHud : MonoBehaviour
    {
        private static readonly int[] Speeds = { 1, 2, 5, 10, 0 };
        private readonly List<Camera> _hidden = new List<Camera>();
        private SiteGenerator _site;
        private GUIStyle _rich;
        private int _applied = int.MinValue;

        private void Awake() => _site = GetComponent<SiteGenerator>();

        private void Start() => Apply();

        private float _reel = 1f, _t0Sim, _t0Reel;

        private void Update()
        {
            // Vitesse réelle mesurée sur ~1 s de temps réel.
            if (Time.realtimeSinceStartup - _t0Reel >= 1f)
            {
                _reel = (Time.timeSinceLevelLoad - _t0Sim) / (Time.realtimeSinceStartup - _t0Reel);
                _t0Sim = Time.timeSinceLevelLoad; _t0Reel = Time.realtimeSinceStartup;
            }
            if (_applied != SimSession.Vitesse) Apply();
            if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame) Quitter();
        }

        private void Apply()
        {
            _applied = SimSession.Vitesse;
            SimSession.AppliquerVitesse();
            // Sans rendu : on coupe les caméras, il ne reste que le calcul (et cette barre).
            if (SimSession.SansRendu)
            {
                foreach (var cam in Camera.allCameras) { cam.enabled = false; _hidden.Add(cam); }
            }
            else
            {
                foreach (var cam in _hidden) if (cam != null) cam.enabled = true;
                _hidden.Clear();
            }
            EditeurAllege(SimSession.SansRendu || SimSession.Mode == SimMode.Optimisation);
        }

        // Pendant un changement de scène, l'aperçu caméra de la vue Scène vise une caméra détruite : on ne le réaffiche qu'en sortie de Play.
        private void OnDestroy() => EditeurAllege(false, false);

        private static int _calquesSauves = int.MinValue;
        private static bool _apercuCache, _hook;

        /// <summary>
        /// Dans l'éditeur, la vue Scène et son aperçu « Cameras » coûtent plus que la simulation elle-même.
        /// En mode Max ou pendant une optimisation, on les vide ; on remet tout en place ensuite. Sans effet dans un build.
        /// </summary>
        private static void EditeurAllege(bool on, bool apercu = true)
        {
#if UNITY_EDITOR
            if (!_hook)
            {
                _hook = true;
                UnityEditor.EditorApplication.playModeStateChanged += st => { if (st == UnityEditor.PlayModeStateChange.EnteredEditMode) EditeurAllege(false); };
            }
            foreach (UnityEditor.SceneView sv in UnityEditor.SceneView.sceneViews)
                if (sv.TryGetOverlay("SceneView/CamerasOverlay", out var ov))
                {
                    if (on && ov.displayed) { ov.displayed = false; _apercuCache = true; }
                    else if (!on && apercu && _apercuCache) ov.displayed = true;
                }
            if (!on && apercu) _apercuCache = false;
            if (on && _calquesSauves == int.MinValue) { _calquesSauves = UnityEditor.Tools.visibleLayers; UnityEditor.Tools.visibleLayers = 0; }
            else if (!on && _calquesSauves != int.MinValue) { UnityEditor.Tools.visibleLayers = _calquesSauves; _calquesSauves = int.MinValue; }
            UnityEditor.SceneView.RepaintAll();
#endif
        }

        private void Quitter()
        {
            if (SimSession.Mode == SimMode.Optimisation && OptimizationRunner.Instance != null) { OptimizationRunner.Instance.Arreter(); return; }
            SimSession.Reinitialiser();
            if (Application.CanStreamedLevelBeLoaded(SimSession.MenuScene)) SceneManager.LoadScene(SimSession.MenuScene);
        }

        private void OnGUI()
        {
            _rich ??= new GUIStyle(GUI.skin.label) { richText = true, fontSize = 12, alignment = TextAnchor.MiddleLeft, wordWrap = false, clipping = TextClipping.Clip };
            var stats = SimStats.Instance;
            var c = _site != null ? _site.Config : null;
            GUILayout.BeginArea(new Rect(0, 0, Screen.width, 34), GUI.skin.box);
            GUILayout.BeginHorizontal();
            foreach (var v in Speeds)
            {
                string label = v == 0 ? "Max (sans rendu)" : "×" + v;
                bool on = SimSession.Vitesse == v;
                if (GUILayout.Toggle(on, label, GUI.skin.button, GUILayout.Width(v == 0 ? 120 : 40), GUILayout.Height(24)) && !on) SimSession.Vitesse = v;
            }
            GUILayout.Space(12);
            if (stats != null)
            {
                var r = stats.Mesure();
                var ts = System.TimeSpan.FromSeconds(r.dureeSimulee);
                string rate = stats.WarmedUp ? $"{r.cartonsParHeure:F0}" : "<i>mise en route</i>";
                string target = c != null ? $" / cible {c.cartonsParHeureCible}" : "";
                string acc = r.accidents == 0 ? "<color=lime>0</color>" : $"<color=red>{r.accidents}</color> (gravité {r.graviteTotale})";
                GUILayout.Label($"<b>{(int)ts.TotalHours:00}:{ts.Minutes:00}:{ts.Seconds:00}</b> (×{_reel:F1})   cartons/h : <b>{rate}</b>{target}   " +
                                $"expédiés {SimStats.Shipped()}   préparés {r.cartonsPrepares}   accidents {acc}   " +
                                $"coût {r.cout:F1}   lignes {(_site != null ? _site.LignesOuvertes : 0)}   {1f / Mathf.Max(1e-4f, Time.unscaledDeltaTime):F0} i/s", _rich, GUILayout.ExpandWidth(true));
            }
            GUILayout.FlexibleSpace();
            if (SimSession.Mode == SimMode.Optimisation && OptimizationRunner.Instance != null)
                GUILayout.Label(OptimizationRunner.Instance.Statut, _rich);
            if (GUILayout.Button(SimSession.Mode == SimMode.Optimisation ? "Arrêter (Échap)" : "Menu (Échap)", GUILayout.Width(120), GUILayout.Height(24))) Quitter();
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }
    }
}
