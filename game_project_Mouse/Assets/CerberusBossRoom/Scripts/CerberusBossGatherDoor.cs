using Unity.Netcode;
using UnityEngine;

namespace CerberusBossRoom
{
    /// <summary>
    /// Cerberus boss room: the boss door opens once every connected player stands in front of it
    /// (inside the gather zone) for <see cref="gatherHoldSeconds"/>. Server decides, all clients animate.
    /// No quests are required. The three side rooms of the castle are sealed in the level geometry.
    /// </summary>
    [DisallowMultipleComponent, RequireComponent(typeof(NetworkObject))]
    public sealed class CerberusBossGatherDoor : NetworkBehaviour
    {
        [SerializeField] private BoxCollider gatherZone;
        [SerializeField] private Transform leftLeaf, rightLeaf;      // pivots at the outer hinges
        [SerializeField] private Collider doorBlocker;               // disabled once the door is half open
        [SerializeField, Tooltip("A point beyond the door (e.g. the arena entrance). Leaves swing towards it.")]
        private Transform openTowards;
        [SerializeField, Range(10f, 120f)] private float openAngle = 95f;
        [SerializeField, Min(.1f)] private float openSeconds = 2.5f;
        [SerializeField, Min(0f)] private float gatherHoldSeconds = 1f;
        [SerializeField, Tooltip("Optional feedback objects (e.g. a light) shown while the door is closed / open.")]
        private GameObject[] showWhenClosed = new GameObject[0], showWhenOpen = new GameObject[0];

        private readonly NetworkVariable<bool> open = new NetworkVariable<bool>();
        private Quaternion leftBase, rightBase;
        private float signL = 1f, signR = -1f, t, gatherSince = -1f;
        private bool shownInit, lastShown;

        public bool IsOpen => open.Value;
        /// <summary>Players inside / connected players, for UI or debugging.</summary>
        public int PlayersInside { get; private set; }
        public int PlayersTotal { get; private set; }

        private void Awake()
        {
            if (leftLeaf) leftBase = leftLeaf.rotation;
            if (rightLeaf) rightBase = rightLeaf.rotation;
            signL = PickSign(leftLeaf); signR = PickSign(rightLeaf);
        }

        private float PickSign(Transform pivot)
        {
            if (!pivot) return 1f;
            var r = pivot.GetComponentInChildren<Renderer>(true);
            Vector3 v = (r ? r.bounds.center : pivot.position + pivot.right) - pivot.position; v.y = 0f;
            Vector3 from = gatherZone ? gatherZone.transform.TransformPoint(gatherZone.center) : pivot.position;
            Vector3 away = openTowards ? openTowards.position - from : pivot.forward; away.y = 0f;
            float plus = Vector3.Dot(Quaternion.AngleAxis(openAngle, Vector3.up) * v, away);
            float minus = Vector3.Dot(Quaternion.AngleAxis(-openAngle, Vector3.up) * v, away);
            return plus >= minus ? 1f : -1f;
        }

        public override void OnNetworkSpawn() { t = open.Value ? 1f : 0f; }

        private void Update()
        {
            t = Mathf.MoveTowards(t, IsSpawned && open.Value ? 1f : 0f, Time.deltaTime / openSeconds);
            float a = openAngle * Mathf.SmoothStep(0f, 1f, t);
            if (leftLeaf) leftLeaf.rotation = Quaternion.AngleAxis(signL * a, Vector3.up) * leftBase;
            if (rightLeaf) rightLeaf.rotation = Quaternion.AngleAxis(signR * a, Vector3.up) * rightBase;
            if (doorBlocker) doorBlocker.enabled = t < .5f;
            Feedback(t > .01f);

            if (!IsSpawned || !IsServer || open.Value || !gatherZone) return;
            int total = 0, inside = 0;
            foreach (var client in NetworkManager.ConnectedClients.Values)
            {
                var p = client.PlayerObject; if (!p) continue; total++;
                Vector3 local = gatherZone.transform.InverseTransformPoint(p.transform.position + Vector3.up * .35f) - gatherZone.center;
                Vector3 h = gatherZone.size * .5f;
                if (Mathf.Abs(local.x) <= h.x && Mathf.Abs(local.y) <= h.y + .5f && Mathf.Abs(local.z) <= h.z) inside++;
            }
            PlayersInside = inside; PlayersTotal = total;
            if (total == 0 || inside < total) { gatherSince = -1f; return; }
            if (gatherSince < 0f) gatherSince = Time.time;
            if (Time.time - gatherSince >= gatherHoldSeconds) open.Value = true;
        }

        private void Feedback(bool isOpen)
        {
            if (shownInit && lastShown == isOpen) return;
            shownInit = true; lastShown = isOpen;
            if (showWhenClosed != null) foreach (var g in showWhenClosed) if (g) g.SetActive(!isOpen);
            if (showWhenOpen != null) foreach (var g in showWhenOpen) if (g) g.SetActive(isOpen);
        }

        [ContextMenu("Test: open now (Play mode, host)")]
        private void TestOpen() { if (IsSpawned && IsServer) open.Value = true; }

        private void OnDrawGizmos()
        {
            if (!gatherZone) return;
            Gizmos.matrix = gatherZone.transform.localToWorldMatrix;
            Color c = Application.isPlaying && open.Value ? new Color(.3f, .6f, 1f) : new Color(1f, .8f, .2f);
            Gizmos.color = new Color(c.r, c.g, c.b, .2f); Gizmos.DrawCube(gatherZone.center, gatherZone.size);
            Gizmos.color = c; Gizmos.DrawWireCube(gatherZone.center, gatherZone.size);
        }
    }
}
