using System.Collections.Generic;
using UnityEngine;

namespace CerberusApproach
{
    /// <summary>
    /// Put this on the Medusa boss (same GameObject as its MouseHealth). Any CerberusSceneExit with the
    /// same group stays locked until this boss is dead / destroyed / despawned. Works for bosses placed
    /// in the scene or spawned at runtime.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CerberusExitGuardian : MonoBehaviour
    {
        public static readonly List<CerberusExitGuardian> Active = new List<CerberusExitGuardian>();
        [SerializeField] private string group = "Medusa";
        private MouseHealth health;
        public string Group => group;
        public MouseHealth Health { get { if (!health) health = GetComponentInParent<MouseHealth>(); return health; } }
        private void OnEnable() { if (!Active.Contains(this)) Active.Add(this); }
        private void OnDisable() { Active.Remove(this); }
    }
}
