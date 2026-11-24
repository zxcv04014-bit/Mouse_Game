using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CerberusApproach
{
    /// <summary>
    /// Scene exit volume (Medusa room → CerberusApproach, and CerberusApproach gate → CerberusBossRoom).
    /// LOCKED until every guardian (the Medusa boss) is defeated; before that the volume does nothing.
    /// Guardians = MouseHealth references in the inspector and/or any object carrying CerberusExitGuardian
    /// with the same group name (use that for a boss prefab spawned at runtime).
    /// A guardian counts as defeated when it is dead, destroyed, despawned or deactivated after having spawned.
    /// If no guardian has ever been seen, the exit stays locked.
    /// When unlocked, all connected players (or any, if requireEveryone is off) must stand inside for holdSeconds;
    /// then the server fades out and loads the destination scene (same flow as MouseLobbyFlow).
    /// </summary>
    [RequireComponent(typeof(BoxCollider))]
    public sealed class CerberusSceneExit : MonoBehaviour
    {
        [SerializeField, Tooltip("Scene path registered in Build Profiles.")]
        private string destinationScene = "Assets/Scenes/CerberusApproach.unity";
        [SerializeField, Tooltip("All connected players must be inside the exit.")]
        private bool requireEveryone = true;
        [SerializeField, Min(0f)] private float holdSeconds = 1f;
        [SerializeField, Tooltip("Extra manual switch (Arm/Disarm). The guardian lock still applies.")]
        private bool armed = true;

        [Header("Lock: defeat the guardian first")]
        [SerializeField] private bool lockUntilGuardiansDefeated = true;
        [SerializeField, Tooltip("Boss health components placed in this scene (e.g. Medusa).")]
        private MouseHealth[] guardians = new MouseHealth[0];
        [SerializeField, Tooltip("Also count CerberusExitGuardian components with this group (for spawned bosses).")]
        private string guardianGroup = "Medusa";

        [Header("Lock: wait for the corridor gate (optional)")]
        [SerializeField, Tooltip("If set, the exit stays locked until this corridor's Cerberus gate has opened.")]
        private CerberusQuestController requireGateOpen;

        [Header("Feedback")]
        [SerializeField] private GameObject[] showWhenLocked = new GameObject[0];
        [SerializeField] private GameObject[] showWhenUnlocked = new GameObject[0];

        private BoxCollider zone;
        private float insideSince = -1f;
        private bool started, warnedScene, forceUnlocked, lastShown, shownInit;
        private readonly HashSet<MouseHealth> seen = new HashSet<MouseHealth>();
        private readonly HashSet<MouseHealth> spawnedOnce = new HashSet<MouseHealth>();

        public bool Armed => armed;
        public bool Unlocked { get; private set; }
        public void Arm() { armed = true; }
        public void Disarm() { armed = false; insideSince = -1f; }

        private void Awake()
        {
            zone = GetComponent<BoxCollider>();
            zone.isTrigger = true;
            ApplyFeedback(false, true);
        }

        private bool GuardiansDefeated()
        {
            if (guardians != null) foreach (var g in guardians) if (g) seen.Add(g);
            foreach (var tag in CerberusExitGuardian.Active)
                if (tag && tag.Health && tag.Group == guardianGroup) seen.Add(tag.Health);
            if (seen.Count == 0) return false;            // nothing to defeat yet → stay locked
            foreach (var h in seen)
            {
                if (h == null) continue;                  // destroyed after death → defeated
                if (h.IsSpawned) spawnedOnce.Add(h);
                if (h.IsDead) continue;
                if (spawnedOnce.Contains(h) && (!h.IsSpawned || !h.gameObject.activeInHierarchy)) continue;
                return false;
            }
            return true;
        }

        private void ApplyFeedback(bool unlocked, bool force = false)
        {
            if (!force && shownInit && lastShown == unlocked) return;
            shownInit = true; lastShown = unlocked;
            if (showWhenLocked != null) foreach (var g in showWhenLocked) if (g) g.SetActive(!unlocked);
            if (showWhenUnlocked != null) foreach (var g in showWhenUnlocked) if (g) g.SetActive(unlocked);
        }

        private void Update()
        {
            Unlocked = forceUnlocked || ((!lockUntilGuardiansDefeated || GuardiansDefeated()) && (requireGateOpen == null || requireGateOpen.GateOpen));
            ApplyFeedback(Unlocked);                      // runs on every client (boss health is networked)

            var nm = NetworkManager.Singleton;
            if (started || !armed || !Unlocked || nm == null || !nm.IsServer || !nm.IsListening || nm.SceneManager == null)
            { insideSince = -1f; return; }

            int total = 0, inside = 0;
            foreach (var client in nm.ConnectedClients.Values)
            {
                var player = client.PlayerObject;
                if (!player) continue;
                total++;
                if (Contains(Feet(player))) inside++;
            }
            bool ready = total > 0 && (requireEveryone ? inside == total : inside > 0);
            if (!ready) { insideSince = -1f; return; }
            if (insideSince < 0f) insideSince = Time.time;
            if (Time.time - insideSince < holdSeconds) return;

            if (string.IsNullOrWhiteSpace(destinationScene) || !Application.CanStreamedLevelBeLoaded(destinationScene))
            {
                if (!warnedScene) Debug.LogWarning("[CerberusSceneExit] destination is not in Build Profiles: " + destinationScene, this);
                warnedScene = true; return;
            }
            started = true;
            StartCoroutine(Load(nm));
        }

        private bool Contains(Vector3 feet)
        {
            Vector3 local = transform.InverseTransformPoint(feet + Vector3.up * .35f) - zone.center;
            Vector3 half = zone.size * .5f;
            return Mathf.Abs(local.x) <= half.x && Mathf.Abs(local.y) <= half.y && Mathf.Abs(local.z) <= half.z;
        }

        private static Vector3 Feet(NetworkObject player)
        {
            var capsule = player.GetComponent<CapsuleCollider>();
            if (!capsule) return player.transform.position;
            Bounds b = capsule.bounds;
            return new Vector3(b.center.x, b.min.y, b.center.z);
        }

        private IEnumerator Load(NetworkManager nm)
        {
            var session = nm.GetComponent<MouseNetworkSession>();
            if (session) session.PrepareSceneTransition(); else MouseSceneTransition.Cover();
            while (!MouseSceneTransition.IsCovered && nm && nm.IsListening) yield return null;
            yield return new WaitForEndOfFrame();
            if (!nm || !nm.IsServer || !nm.IsListening) { started = false; MouseSceneTransition.Reveal(); yield break; }
            var result = nm.SceneManager.LoadScene(System.IO.Path.GetFileNameWithoutExtension(destinationScene), LoadSceneMode.Single);
            if (result != SceneEventProgressStatus.Started)
            {
                started = false; insideSince = -1f;
                MouseSceneTransition.Reveal();
                Debug.LogWarning("[CerberusSceneExit] scene change could not start: " + result, this);
            }
        }

        [ContextMenu("Test: unlock now (Play mode, host)")]
        private void TestUnlock() { forceUnlocked = true; Debug.Log("[CerberusSceneExit] test unlock", this); }

        private void OnDrawGizmos()
        {
            var box = GetComponent<BoxCollider>(); if (!box) return;
            bool open = Application.isPlaying && Unlocked;
            Gizmos.matrix = transform.localToWorldMatrix;
            Color c = open ? new Color(.3f, .6f, 1f) : new Color(1f, .25f, .2f);
            Gizmos.color = new Color(c.r, c.g, c.b, .25f); Gizmos.DrawCube(box.center, box.size);
            Gizmos.color = c; Gizmos.DrawWireCube(box.center, box.size);
        }
    }
}
