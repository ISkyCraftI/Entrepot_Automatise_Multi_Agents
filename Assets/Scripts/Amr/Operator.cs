using System;
using System.Collections;
using Entrepot.Convoyage;
using Entrepot.Humains;
using Entrepot.Modele;
using UnityEngine;

namespace Entrepot.Amr
{
    /// <summary>Opérateur humain (diagramme : Operator). Il marche grâce à <see cref="HumanAgent"/>.</summary>
    [RequireComponent(typeof(HumanAgent))]
    public abstract class Operator : MonoBehaviour
    {
        protected HumanAgent Walker { get; private set; }
        protected Animator Anim { get; private set; }
        private static readonly int PickParam = Animator.StringToHash("Prelevement");

        /// <summary>Carton tenu dans les mains (null si les mains sont libres).</summary>
        public ConveyorItem Holding { get; protected set; }
        public bool Busy { get; protected set; }
        public string CurrentTask { get; protected set; } = "";
        /// <summary>Temps passé sur une tâche, pour le taux d'utilisation.</summary>
        public float BusyTime { get; private set; }

        protected virtual void Update()
        {
            if (Busy) BusyTime += Time.deltaTime;
        }

        protected virtual void Awake()
        {
            Walker = GetComponent<HumanAgent>();
            Anim = GetComponentInChildren<Animator>();
        }

        private void LateUpdate()
        {
            if (Holding != null)
                Holding.transform.position = transform.position + transform.forward * 0.42f + Vector3.up * 0.95f;
        }

        protected void SetWorking(bool on)
        {
            if (Anim != null && Anim.runtimeAnimatorController != null) Anim.SetBool(PickParam, on);
        }

        protected IEnumerator WalkTo(Vector3 p, float timeout = 90f)
        {
            Walker.MoveTo(p);
            float t = 0f;
            while (!Walker.HasArrived && t < timeout) { t += Time.deltaTime; yield return null; }
        }

        protected IEnumerator Face(Vector3 p, float duration = 0.4f)
        {
            var d = p - transform.position; d.y = 0f;
            if (d.sqrMagnitude < 1e-4f) yield break;
            var from = transform.rotation; var to = Quaternion.LookRotation(d.normalized, Vector3.up);
            for (float t = 0f; t < duration; t += Time.deltaTime) { transform.rotation = Quaternion.Slerp(from, to, t / duration); yield return null; }
            transform.rotation = to;
        }

        protected void Grab(ConveyorItem item)
        {
            Holding = item;
            item.transform.SetParent(transform, true);
        }

        protected void EndTask()
        {
            Busy = false;
            CurrentTask = "";
            SetWorking(false);
            Walker.Release();
        }
    }
}
