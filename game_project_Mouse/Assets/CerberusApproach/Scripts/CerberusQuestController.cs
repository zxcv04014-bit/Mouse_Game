using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace CerberusApproach
{
    /// <summary>
    /// Server-authoritative quest flow for the Cerberus approach corridor.
    ///  1) Bow: hit all archery targets → portcullis sinks into the floor.
    ///  2) Hammer: hit the cracked wall N times → it breaks (broken mesh + flying chunks).
    ///  3) Sword: cut the three vine segments (ForestCuttableBrush, same as the forest puzzle) → vines gone.
    ///  4) All three done + every player inside Trigger_BossGather → the Cerberus gate opens.
    /// Weapon checks happen on the server (arrow hit → CerberusArcheryTarget, melee hit → CerberusHammerWall).
    /// Visuals are rebuilt on every client from the synced state.
    /// </summary>
    [DisallowMultipleComponent, RequireComponent(typeof(NetworkObject))]
    public sealed class CerberusQuestController : NetworkBehaviour
    {
        [Header("1. Archery targets → portcullis")]
        [SerializeField] private Transform[] targetPivots = new Transform[0];   // swing pivots, same order as target index
        [SerializeField] private Transform portcullisPivot;
        [SerializeField] private Collider portcullisBlocker;
        [SerializeField, Min(.1f)] private float portcullisDrop = 9.2f, portcullisSeconds = 2.5f;

        [Header("2. Hammer wall")]
        [SerializeField, Min(1)] private int wallHitsRequired = 5;
        [SerializeField, Min(0f)] private float wallHitCooldown = .25f;
        [SerializeField] private GameObject[] wallIntact = new GameObject[0];
        [SerializeField] private GameObject[] wallBroken = new GameObject[0];
        [SerializeField] private Transform[] wallChunks = new Transform[0];
        [SerializeField] private Collider wallBlocker;
        [SerializeField] private Transform wallShake;

        [Header("3. Vines (sword)")]
        [SerializeField] private ForestCuttableBrush[] vineSegments = new ForestCuttableBrush[0];
        [SerializeField] private GameObject vinesCut;

        [Header("4. Gather → Cerberus gate")]
        [SerializeField] private BoxCollider gatherZone;
        [SerializeField] private Transform gateLeft, gateRight;
        [SerializeField] private Collider gateBlocker;
        [SerializeField] private Transform gateOpenTowards;            // e.g. Socket_CerberusArena
        [SerializeField, Range(10f, 120f)] private float gateOpenAngle = 80f;
        [SerializeField, Min(.1f)] private float gateSeconds = 2.2f, gatherHoldSeconds = 1f;

        private readonly NetworkVariable<int> targetMask = new NetworkVariable<int>();
        private readonly NetworkVariable<int> wallHits = new NetworkVariable<int>();
        private readonly NetworkVariable<bool> gateOpen = new NetworkVariable<bool>();

        private Vector3 portcullisStart; private float portcullisT;
        private Quaternion[] targetBase; private float[] targetSwingStart;
        private Quaternion gateLBase, gateRBase; private float gateSignL = 1f, gateSignR = -1f, gateT;
        private float wallShakeUntil; private Vector3 wallShakeBase; private bool wallBrokenApplied, vinesApplied, wallInit, vinesInit;
        private double nextWallHit; private float gatherSince = -1f;

        public int TargetCount => targetPivots != null ? targetPivots.Length : 0;
        public bool TargetsDone => TargetCount > 0 && targetMask.Value == (1 << TargetCount) - 1;
        public bool WallBroken => wallHits.Value >= wallHitsRequired;
        public bool VinesDone { get { if (vineSegments == null || vineSegments.Length == 0) return false; foreach (var v in vineSegments) if (!v || !v.IsCut) return false; return true; } }
        public bool GateOpen => gateOpen.Value;

        private void Awake()
        {
            if (portcullisPivot) portcullisStart = portcullisPivot.position;
            int n = TargetCount; targetBase = new Quaternion[n]; targetSwingStart = new float[n];
            for (int i = 0; i < n; i++) { targetBase[i] = targetPivots[i] ? targetPivots[i].localRotation : Quaternion.identity; targetSwingStart[i] = -100f; }
            if (gateLeft) gateLBase = gateLeft.rotation;
            if (gateRight) gateRBase = gateRight.rotation;
            gateSignL = PickGateSign(gateLeft); gateSignR = PickGateSign(gateRight);
            if (wallShake) wallShakeBase = wallShake.localPosition;
        }

        private float PickGateSign(Transform pivot)
        {
            if (!pivot) return 1f;
            var r = pivot.GetComponentInChildren<Renderer>(true);
            Vector3 v = (r ? r.bounds.center : pivot.position + pivot.right) - pivot.position; v.y = 0f;
            Vector3 away = gateOpenTowards ? gateOpenTowards.position - (gatherZone ? gatherZone.transform.position : pivot.position) : pivot.forward;
            away.y = 0f;
            float plus = Vector3.Dot(Quaternion.AngleAxis(gateOpenAngle, Vector3.up) * v, away);
            float minus = Vector3.Dot(Quaternion.AngleAxis(-gateOpenAngle, Vector3.up) * v, away);
            return plus >= minus ? 1f : -1f;
        }

        public override void OnNetworkSpawn()
        {
            targetMask.OnValueChanged += OnTargets;
            wallHits.OnValueChanged += OnWallHits;
            gateOpen.OnValueChanged += OnGate;
            ApplyAll(true);
        }
        public override void OnNetworkDespawn()
        {
            targetMask.OnValueChanged -= OnTargets;
            wallHits.OnValueChanged -= OnWallHits;
            gateOpen.OnValueChanged -= OnGate;
        }

        // ---------- server entry points (called from the team's combat code) ----------
        public bool TryArrow(int index, NetworkMousePlayer player)
        {
            if (!IsSpawned || !IsServer || index < 0 || index >= TargetCount || !player || !player.IsAlive || !player.HasBow) return false;
            int bit = 1 << index; if ((targetMask.Value & bit) != 0) return false;
            targetMask.Value |= bit; return true;
        }

        public bool TryHammer(NetworkMousePlayer player)
        {
            if (!IsSpawned || !IsServer || WallBroken || !player || !player.IsAlive || !player.HasHammer) return false;
            double now = NetworkManager.ServerTime.Time; if (now < nextWallHit) return false;
            nextWallHit = now + wallHitCooldown;
            wallHits.Value++; return true;
        }

        // ---------- visuals ----------
        private void OnTargets(int previous, int current)
        {
            for (int i = 0; i < TargetCount; i++)
                if ((current & (1 << i)) != 0 && (previous & (1 << i)) == 0)
                {
                    targetSwingStart[i] = Time.time;
                    if (targetPivots[i]) GameSfx.Play("SFX_TargetHit", Center(targetPivots[i]), .9f, Random.Range(.95f, 1.08f), 3f, 35f);
                }
            // Last target: the portcullis sinks into the floor.
            int all = (1 << TargetCount) - 1;
            if (TargetCount > 0 && current == all && previous != all && portcullisPivot)
                GameSfx.Play("SFX_PortcullisLower", Center(portcullisPivot), 1f, 1f, 6f, 60f);
        }

        // Gate leaves swing open.
        private void OnGate(bool previous, bool current)
        {
            if (!current || previous) return;
            Vector3 at = gateLeft && gateRight ? (Center(gateLeft) + Center(gateRight)) * .5f : gateBlocker ? gateBlocker.bounds.center : transform.position;
            GameSfx.Play("SFX_CastleGateOpen", at, 1f, 1f, 8f, 80f);
        }

        private static Vector3 Center(Transform t)
        {
            var r = t.GetComponentInChildren<Renderer>(true);
            return r ? r.bounds.center : t.position;
        }
        private void OnWallHits(int previous, int current) { if (current > previous) wallShakeUntil = Time.time + .25f; }

        private void ApplyAll(bool instant)
        {
            // late joiners: snap to the current state without replaying animations
            if (instant) { portcullisT = TargetsDone ? 1f : 0f; gateT = gateOpen.Value ? 1f : 0f; }
            ApplyWall(); ApplyVines();
        }

        private void ApplyWall()
        {
            bool broken = WallBroken;
            if (wallInit && broken == wallBrokenApplied) return;
            bool launch = wallInit && broken && !wallBrokenApplied;   // only fly chunks when it breaks live
            wallInit = true; wallBrokenApplied = broken;
            foreach (var g in wallIntact) if (g) g.SetActive(!broken);
            foreach (var g in wallBroken) if (g) g.SetActive(broken);
            if (wallBlocker) wallBlocker.enabled = !broken;
            if (launch) GameSfx.Play("SFX_WallBreak", wallBlocker ? wallBlocker.bounds.center : transform.position, 1f, Random.Range(.95f, 1.03f), 6f, 60f);
            if (broken) { if (launch) LaunchChunks(); else foreach (var t in wallChunks) if (t) t.gameObject.SetActive(false); }
        }

        private void LaunchChunks()
        {
            Vector3 c = wallBlocker ? wallBlocker.bounds.center : transform.position;
            var rnd = new System.Random(7);
            foreach (var t in wallChunks)
            {
                if (!t) continue;
                t.gameObject.SetActive(true);
                var col = t.GetComponent<Collider>(); if (!col) { var mc = t.gameObject.AddComponent<MeshCollider>(); mc.convex = true; col = mc; }
                var rb = t.GetComponent<Rigidbody>(); if (!rb) rb = t.gameObject.AddComponent<Rigidbody>();
                rb.mass = 30f; rb.isKinematic = false;
                Vector3 dir = (t.position - c); dir.y = 0f; if (dir.sqrMagnitude < .01f) dir = Vector3.forward;
                rb.linearVelocity = dir.normalized * (2f + (float)rnd.NextDouble() * 2f) + Vector3.up * (1.5f + (float)rnd.NextDouble() * 2f);
                rb.angularVelocity = new Vector3((float)rnd.NextDouble() - .5f, (float)rnd.NextDouble() - .5f, (float)rnd.NextDouble() - .5f) * 6f;
                Destroy(rb, 4f); Destroy(col, 4.05f);               // settle, then become pure decoration (never blocks players for long)
            }
        }

        private void ApplyVines()
        {
            bool done = VinesDone;
            if (vinesInit && done == vinesApplied) return;
            vinesInit = true; vinesApplied = done;
            if (vinesCut) vinesCut.SetActive(done);
        }

        private void Update()
        {
            if (!IsSpawned) return;
            // portcullis
            portcullisT = Mathf.MoveTowards(portcullisT, TargetsDone ? 1f : 0f, Time.deltaTime / portcullisSeconds);
            if (portcullisPivot) portcullisPivot.position = portcullisStart + Vector3.down * (portcullisDrop * Mathf.SmoothStep(0f, 1f, portcullisT));
            if (portcullisBlocker) portcullisBlocker.enabled = portcullisT < .5f;
            // targets: swing when hit, then hang tilted (= done)
            for (int i = 0; i < TargetCount; i++)
            {
                if (!targetPivots[i]) continue;
                bool hit = (targetMask.Value & (1 << i)) != 0;
                float t = Time.time - targetSwingStart[i];
                float angle = hit ? (t < 2.5f ? 28f * Mathf.Exp(-1.6f * t) * Mathf.Cos(t * 7f) + 18f * (1f - Mathf.Exp(-3f * t)) : 18f) : 0f;
                targetPivots[i].localRotation = targetBase[i] * Quaternion.Euler(angle, 0f, 0f);
            }
            // wall
            ApplyWall();
            if (wallShake) wallShake.localPosition = wallShakeBase + (Time.time < wallShakeUntil ? Random.insideUnitSphere * .03f : Vector3.zero);
            // vines
            ApplyVines();
            // gate
            gateT = Mathf.MoveTowards(gateT, gateOpen.Value ? 1f : 0f, Time.deltaTime / gateSeconds);
            float a = gateOpenAngle * Mathf.SmoothStep(0f, 1f, gateT);
            if (gateLeft) gateLeft.rotation = Quaternion.AngleAxis(gateSignL * a, Vector3.up) * gateLBase;
            if (gateRight) gateRight.rotation = Quaternion.AngleAxis(gateSignR * a, Vector3.up) * gateRBase;
            if (gateBlocker) gateBlocker.enabled = gateT < .5f;

            if (!IsServer || gateOpen.Value) return;
            if (!(TargetsDone && WallBroken && VinesDone) || !gatherZone) { gatherSince = -1f; return; }
            int total = 0, inside = 0;
            foreach (var client in NetworkManager.ConnectedClients.Values)
            {
                var p = client.PlayerObject; if (!p) continue; total++;
                Vector3 local = gatherZone.transform.InverseTransformPoint(p.transform.position + Vector3.up * .35f) - gatherZone.center;
                Vector3 h = gatherZone.size * .5f;
                if (Mathf.Abs(local.x) <= h.x && Mathf.Abs(local.y) <= h.y + .5f && Mathf.Abs(local.z) <= h.z) inside++;
            }
            if (total == 0 || inside < total) { gatherSince = -1f; return; }
            if (gatherSince < 0f) gatherSince = Time.time;
            if (Time.time - gatherSince >= gatherHoldSeconds) gateOpen.Value = true;
        }
    }
}
