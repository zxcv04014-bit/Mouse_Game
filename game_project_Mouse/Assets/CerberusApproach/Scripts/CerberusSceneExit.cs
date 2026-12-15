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

        [Header("Burrow: enter by dropping into a hole (Medusa's burrow)")]
        [SerializeField, Tooltip("Players must drop into the hole at this object's position: walking onto it makes the mouse hop in "
            + "and sink out of sight. The scene changes once everyone is down there, not while they stand on top.")]
        private bool enterByBurrow;
        [SerializeField, Min(.3f), Tooltip("Radius of the hole opening (stepping inside it starts the drop).")]
        private float burrowRadius = 1.5f;
        [SerializeField, Min(.8f)] private float burrowDepth = 2.6f;
        [SerializeField] private AudioClip burrowDropSound;
        [SerializeField, Range(0f, 1f)] private float burrowDropVolume = .8f;

        [Header("Feedback")]
        [SerializeField] private GameObject[] showWhenLocked = new GameObject[0];
        [SerializeField] private GameObject[] showWhenUnlocked = new GameObject[0];

        private BoxCollider zone;
        private float insideSince = -1f;
        private bool started, warnedScene, forceUnlocked, lastShown, shownInit;
        private readonly HashSet<MouseHealth> seen = new HashSet<MouseHealth>();
        private readonly HashSet<MouseHealth> spawnedOnce = new HashSet<MouseHealth>();
        private Vector3 floorMeasuredAt = new Vector3(float.NaN, 0f, 0f);
        private float floorY;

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
            if (enterByBurrow && armed && Unlocked) UpdateLocalBurrowDrop(nm);
            if (started || !armed || !Unlocked || nm == null || !nm.IsServer || !nm.IsListening || nm.SceneManager == null)
            { insideSince = -1f; return; }

            int total = 0, inside = 0;
            foreach (var client in nm.ConnectedClients.Values)
            {
                var player = client.PlayerObject;
                if (!player) continue;
                total++;
                if (enterByBurrow ? InBurrow(player) : Contains(Feet(player))) inside++;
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

        // ---- burrow mode ----
        // The floor around the hole: the highest hit of a ring of rays just outside it (what's under the hole itself
        // may be broken scenery), re-measured whenever the exit moves (Medusa's outro moves it onto her hole).
        private float BurrowFloor()
        {
            if (floorMeasuredAt == transform.position) return floorY;
            floorMeasuredAt = transform.position;
            float best = float.NegativeInfinity;
            for (int i = 0; i < 12; i++)
            {
                float a = i / 12f * Mathf.PI * 2f;
                Vector3 at = transform.position + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * (burrowRadius + 1.2f) + Vector3.up * 2.5f;
                foreach (var hit in Physics.RaycastAll(at, Vector3.down, 6f, ~0, QueryTriggerInteraction.Ignore))
                    if (!hit.collider.GetComponentInParent<NetworkMousePlayer>() && hit.point.y > best) best = hit.point.y;
            }
            floorY = float.IsInfinity(best) ? transform.position.y : best;
            return floorY;
        }

        private bool OverHole(Vector3 feet, float extra)
        {
            Vector3 d = feet - transform.position; d.y = 0f;
            return d.magnitude <= burrowRadius + extra;
        }

        // Server: a mouse counts once it is down in the hole, not while it stands on the rim.
        private bool InBurrow(NetworkObject player)
        {
            var travel = player.GetComponent<MouseBurrowTravel>();
            if (travel && travel.IsDown) return true;     // host's own mouse (and the owner's view)
            Vector3 feet = player.transform.position;
            return OverHole(feet, .8f) && feet.y < BurrowFloor() - burrowDepth * .6f;
        }

        // Every client: its own mouse hops in when it steps onto the hole.
        private void UpdateLocalBurrowDrop(NetworkManager nm)
        {
            if (nm == null || !nm.IsClient || !nm.IsListening) return;
            var local = nm.LocalClient?.PlayerObject;
            if (!local) return;
            var mouse = local.GetComponent<NetworkMousePlayer>();
            if (mouse && (!mouse.IsAlive || mouse.IsPetrified)) return;
            var existing = local.GetComponent<MouseBurrowTravel>();
            if (existing && existing.IsBusy) return;
            Vector3 feet = Feet(local);
            float floor = BurrowFloor();
            if (!OverHole(feet, -.25f) || feet.y < floor - .6f || feet.y > floor + 1.2f) return;
            MouseBurrowTravel.For(local.gameObject).BeginDrop(new Vector3(transform.position.x, floor, transform.position.z),
                burrowDepth, burrowRadius, burrowDropSound, burrowDropVolume);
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
            // Never hang on the fade: if the overlay cannot reach full black, load anyway.
            float coverDeadline = Time.unscaledTime + MouseSceneTransition.FadeOutSeconds + 1.5f;
            while (!MouseSceneTransition.IsCovered && Time.unscaledTime < coverDeadline && nm && nm.IsListening) yield return null;
            yield return new WaitForEndOfFrame();
            string sceneName = System.IO.Path.GetFileNameWithoutExtension(destinationScene);
            // In multiplayer a client's synchronization (or another scene event) can block a new load for a moment:
            // keep retrying behind the black screen instead of revealing and dropping the request.
            float retryDeadline = Time.unscaledTime + 8f;
            SceneEventProgressStatus result;
            while (true)
            {
                if (!nm || !nm.IsServer || !nm.IsListening) { started = false; MouseSceneTransition.Reveal(); yield break; }
                result = nm.SceneManager.LoadScene(sceneName, LoadSceneMode.Single);
                if (result != SceneEventProgressStatus.SceneEventInProgress || Time.unscaledTime >= retryDeadline) break;
                yield return new WaitForSecondsRealtime(.25f);
            }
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
