using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Entrepot.Site
{
    /// <summary>
    /// Caméras placées aux points clés du site. Touches 1 à 9 : choisir une vue ; Tab : vue suivante.
    /// Seule la caméra choisie est active. Les caméras sont les enfants de cet objet (modifiables dans l'éditeur).
    /// </summary>
    public sealed class CameraSwitcher : MonoBehaviour
    {
        [SerializeField] private int _startIndex;
        [SerializeField] private bool _showLabel = true;

        private readonly List<Camera> _cams = new List<Camera>();
        private int _current = -1;

        public Camera Current => _current >= 0 && _current < _cams.Count ? _cams[_current] : null;

        private void Awake()
        {
            _cams.Clear();
            foreach (Transform c in transform) { var cam = c.GetComponent<Camera>(); if (cam != null) _cams.Add(cam); }
            Select(_startIndex);
        }

        public void Select(int i)
        {
            if (_cams.Count == 0) return;
            _current = ((i % _cams.Count) + _cams.Count) % _cams.Count;
            for (int k = 0; k < _cams.Count; k++) _cams[k].enabled = k == _current;
        }

        private void Update()
        {
            var kb = Keyboard.current;
            if (kb == null) return;
            if (kb.tabKey.wasPressedThisFrame) Select(_current + 1);
            for (int k = 0; k < Mathf.Min(9, _cams.Count); k++)
                if (kb[(Key)((int)Key.Digit1 + k)].wasPressedThisFrame) Select(k);
        }

        private void OnGUI()
        {
            if (!_showLabel || Current == null) return;
            var style = new GUIStyle(GUI.skin.box) { fontSize = 14, alignment = TextAnchor.MiddleCenter };
            GUI.Box(new Rect(Screen.width - 352, 40, 340, 26), $"Caméra {_current + 1}/{_cams.Count} : {Current.name}   (1-9, Tab)", style);
        }
    }
}
