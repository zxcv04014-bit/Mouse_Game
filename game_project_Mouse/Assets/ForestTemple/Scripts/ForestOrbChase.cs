using Unity.Netcode;
using UnityEngine;

namespace ForestTemple
{
    [RequireComponent(typeof(NetworkObject))]
    public sealed class ForestOrbChase : NetworkBehaviour
    {
        [SerializeField] private Transform[] orbs;
        [SerializeField] private Transform[] bugs;
        [SerializeField] private Transform[] doors;
        [SerializeField] private Collider gate;
        [SerializeField, Tooltip("Plays on every client when the gate starts opening.")] private AudioClip gateOpenSound;
        [SerializeField, Range(0f, 1f)] private float gateOpenVolume = .8f;
        [SerializeField] private Collider walkSurface;
        [SerializeField] private ForestBeetleHideout[] hideouts;
        private readonly NetworkList<int> hidden = new NetworkList<int>();
        [SerializeField] private float roamSpeed = 1.4f;
        [SerializeField] private float fleeSpeed = 5.2f;
        [SerializeField] private float scareRange = 4.2f;
        private readonly NetworkList<int> sockets = new NetworkList<int>();
        private readonly NetworkVariable<int> completed = new NetworkVariable<int>();
        private Vector3[] homes, headings;
        private float[] escapeUntil;
        private ForestGateSwing[] doorSwings;
        private float doorOpen;
        private float[] movementSpeeds, emergeUntil, safeUntil;
        private readonly RaycastHit[] obstacleHits = new RaycastHit[16];
        private NetworkGrabbable[] grabs;
        private System.Action[] releaseHandlers;
        private static readonly float[] Turns = { 0f, 42f, -42f, 85f, -85f, 135f, -135f, 180f };

        private void Awake()
        {
            homes = System.Array.ConvertAll(bugs, bug => bug.position);
            headings = System.Array.ConvertAll(bugs, bug => bug.forward);
            escapeUntil = new float[bugs.Length];
            movementSpeeds = new float[bugs.Length];
            emergeUntil = new float[bugs.Length];
            safeUntil = new float[bugs.Length];
            // Same hinge swing as the zone 1-3 gates (the leaves are pivoted on their hinge edges).
            doorSwings = new ForestGateSwing[doors.Length];
            for (int i = 0; i < doors.Length; i++)
                doorSwings[i] = new ForestGateSwing(doors[i], doors[doors.Length - 1 - i], i == 0 ? gateOpenSound : null, gateOpenVolume);
        }

        public override void OnNetworkSpawn()
        {
            foreach (var orb in orbs) orb.gameObject.SetActive(false);
            grabs = System.Array.ConvertAll(bugs, bug => bug.GetComponent<NetworkGrabbable>());
            if (!IsServer) return;
            sockets.Clear();
            hidden.Clear();
            releaseHandlers = new System.Action[bugs.Length];
            for (int i = 0; i < bugs.Length; i++)
            {
                sockets.Add(-1);
                hidden.Add(0);
                int index = i;
                releaseHandlers[i] = () => Place(index);
                grabs[i].ReleasedOnServer += releaseHandlers[i];
            }
        }

        public override void OnNetworkDespawn()
        {
            if (releaseHandlers == null) return;
            for (int i = 0; i < grabs.Length; i++)
                grabs[i].ReleasedOnServer -= releaseHandlers[i];
            releaseHandlers = null;
        }

        private void Place(int index)
        {
            if (sockets[index] >= 0 || completed.Value >= orbs.Length) return;
            var body = bugs[index].GetComponent<Rigidbody>();
            if (!Nearby(body.position, orbs[1].position, 2.6f)) return;
            sockets[index] = completed.Value;
            completed.Value++;
        }

        private bool HasHideout(int index) => hideouts != null && index < hideouts.Length && hideouts[index];

        /// <summary>Test cheat (server): every beetle is put in a socket.</summary>
        public bool ServerDevSolve()
        {
            if (!IsServer || !IsSpawned || completed.Value >= orbs.Length || sockets.Count != bugs.Length) return false;
            for (int i = 0; i < bugs.Length && completed.Value < orbs.Length; i++)
            {
                if (sockets[i] >= 0) continue;
                sockets[i] = completed.Value;
                completed.Value++;
            }
            return true;
        }

        public bool TryFlush(ForestBeetleHideout target)
        {
            if (!IsSpawned || !IsServer || completed.Value >= orbs.Length || hidden.Count != bugs.Length)
                return false;
            int index = System.Array.IndexOf(hideouts, target);
            if (index < 0 || index >= bugs.Length || hidden[index] == 0) return false;
            var body = grabs[index].GetComponent<Rigidbody>();
            if (!Ground(target.Exit.position, out var exit)) return false;
            headings[index] = target.Exit.forward;
            body.position = exit;
            body.rotation = Quaternion.LookRotation(headings[index]);
            movementSpeeds[index] = fleeSpeed;
            emergeUntil[index] = Time.fixedTime + .48f;
            safeUntil[index] = Time.fixedTime + 2.4f;
            // Keep the prop locked until the new pose is published by the server tick.
            hidden[index] = 0;
            return true;
        }

        private static bool Alive(NetworkObject obj) =>
            obj && obj.TryGetComponent<NetworkMousePlayer>(out var player) && player.IsAlive;

        private static float FlatDistance(Vector3 a, Vector3 b) =>
            Vector3.ProjectOnPlane(a - b, Vector3.up).magnitude;

        private static bool Nearby(Vector3 a, Vector3 b, float range) =>
            Mathf.Abs(a.y - b.y) < 2.4f && FlatDistance(a, b) <= range;

        private bool Ground(Vector3 point, out Vector3 grounded)
        {
            grounded = point;
            if (!walkSurface.Raycast(new Ray(point + Vector3.up * 2f, Vector3.down), out var hit, 4f)) return false;
            grounded.y = hit.point.y + .025f;
            return true;
        }

        private void FixedUpdate()
        {
            if (!IsSpawned || !IsServer) return;
            float step = Time.fixedDeltaTime;
            for (int i = 0; i < bugs.Length; i++)
            {
                if (sockets.Count != bugs.Length || hidden.Count != bugs.Length || sockets[i] >= 0 || hidden[i] != 0 || grabs[i].HasControlLease)
                {
                    movementSpeeds[i] = 0f;
                    continue;
                }
                var body = bugs[i].GetComponent<Rigidbody>();
                Vector3 position = body.position;
                if (position.y < homes[i].y - 2f)
                {
                    body.position = homes[i];
                    movementSpeeds[i] = 0f;
                    if (!body.isKinematic) body.linearVelocity = Vector3.zero;
                    continue;
                }
                Vector3 escape = Vector3.zero;
                float nearest = scareRange;
                foreach (var client in NetworkManager.ConnectedClients.Values)
                {
                    if (!Alive(client.PlayerObject)) continue;
                    Vector3 player = client.PlayerObject.transform.position;
                    float distance = FlatDistance(position, player);
                    if (distance >= nearest || !Nearby(position, player, scareRange)) continue;
                    nearest = distance;
                    escape = Vector3.ProjectOnPlane(position - player, Vector3.up).normalized;
                }
                bool fleeing = nearest < scareRange;
                bool emerging = Time.fixedTime < emergeUntil[i];
                bool seekingHideout = fleeing && !emerging && Time.fixedTime >= safeUntil[i] && HasHideout(i);
                Vector3 toHideout = seekingHideout
                    ? Vector3.ProjectOnPlane(hideouts[i].Entrance.position - position, Vector3.up) : Vector3.zero;
                if (seekingHideout && toHideout.sqrMagnitude <= .84f * .84f)
                {
                    hidden[i] = 1;
                    continue;
                }
                Vector3 direction = headings[i];
                if (emerging) direction = hideouts[i].Exit.forward;
                else if (seekingHideout) direction = toHideout.normalized;
                else if (fleeing)
                {
                    if (Time.fixedTime >= escapeUntil[i] || Vector3.Dot(direction, escape) < -.4f)
                    {
                        if (escape.sqrMagnitude > .01f) direction = escape;
                        escapeUntil[i] = Time.fixedTime + .48f;
                    }
                }
                else
                {
                    escapeUntil[i] = 0f;
                    direction = Quaternion.AngleAxis(Mathf.Sin(Time.fixedTime * 1.55f + i * 2.2f) * 7f,
                        Vector3.up) * direction;
                }
                float targetSpeed = fleeing || emerging ? fleeSpeed : roamSpeed;
                float speed = movementSpeeds[i] = Mathf.MoveTowards(movementSpeeds[i], targetSpeed, 16f * step);
                foreach (float turn in Turns)
                {
                    Vector3 heading = Quaternion.AngleAxis(turn, Vector3.up) * direction;
                    Vector3 candidate = position + heading * (speed * step);
                    if (FlatDistance(candidate, homes[i]) > 12f || !Ground(candidate, out candidate) ||
                        !Ground(candidate + heading * .55f, out _)) continue;
                    if (Blocked(body, position, heading, speed * step + .22f)) continue;
                    candidate.y = Mathf.MoveTowards(position.y, candidate.y, 2.4f * step);
                    body.position = candidate;
                    body.rotation = Quaternion.RotateTowards(body.rotation, Quaternion.LookRotation(heading), 660f * step);
                    if (!body.isKinematic) body.linearVelocity = Vector3.zero;
                    headings[i] = heading;
                    break;
                }
            }
        }

        private bool Blocked(Rigidbody body, Vector3 position, Vector3 heading, float distance)
        {
            int count = Physics.SphereCastNonAlloc(position + Vector3.up * .36f, .28f, heading, obstacleHits,
                distance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
                if (obstacleHits[i].rigidbody != body) return true;
            return false;
        }

        private void Update()
        {
            if (!IsSpawned || sockets.Count != bugs.Length || hidden.Count != bugs.Length) return;
            for (int i = 0; i < bugs.Length; i++)
            {
                bool inside = hidden[i] != 0;
                bool parked = sockets[i] >= 0;
                if (HasHideout(i)) hideouts[i].ShowOccupied(inside);
                var collider = bugs[i].GetComponent<Collider>();
                grabs[i].PhysicsLocked = inside || parked;
                bool canGrab = !inside && !parked;
                if (collider.enabled != canGrab) collider.enabled = canGrab;
                // The child visual can be hidden without despawning the network prop.
                Transform visual = bugs[i].Find("Blender Crawl Visual");
                if (visual && visual.gameObject.activeSelf == inside) visual.gameObject.SetActive(!inside);
                if (inside) bugs[i].GetComponent<Rigidbody>().isKinematic = true;
                if (!parked) continue;
                var body = bugs[i].GetComponent<Rigidbody>();
                body.isKinematic = true;
                body.position = orbs[sockets[i]].position - Vector3.up * .37f;
                body.rotation = Quaternion.identity;
            }

            doorOpen = Mathf.MoveTowards(doorOpen, completed.Value >= orbs.Length ? 1f : 0f, Time.deltaTime / 1.2f);
            float swing = 95f * Mathf.SmoothStep(0f, 1f, doorOpen);
            for (int d = 0; d < doorSwings.Length; d++) doorSwings[d].Apply(swing); // by index: the swing remembers its last angle
            gate.enabled = doorOpen < 1f;

        }

    }
}
