using Unity.Netcode;
using UnityEngine;

namespace ForestTemple
{
    // Battle bridge plaza: walking into the plaza (past its entrance strip, not only onto the centre medallion) seals both bridge entrances
    // and wakes the stone guardians, two first, then the big one. Clearing both waves lifts the seals for good.
    // If nobody alive is left inside the plaza for a while, everything resets (seals open, guardians back on their spots).
    [DisallowMultipleComponent, RequireComponent(typeof(NetworkObject))]
    public sealed class ForestGuardianArena : NetworkBehaviour
    {
        private enum Phase : byte { Dormant, WaveOne, WaveTwo, Cleared }

        [SerializeField] private Transform center;
        [SerializeField, Tooltip("Off: no guardian fight. The plaza is a laser statue puzzle instead (ForestLaserStatues on this object), "
            + "which clears the plaza when solved. Set the guardians inactive in the scene.")]
        private bool guardianFight = true;
        [SerializeField, Min(2f)] private float radius = 7f;
        [SerializeField, Min(.5f), Tooltip("Stepping this close to the centre medallion starts the fight.")]
        private float triggerRadius = 2.4f;
        [SerializeField, Min(0f), Tooltip("Walking this far past the seal line into the plaza also starts the fight, so nobody can skirt along the wall around the medallion.")]
        private float entryDepth = 1.2f;
        [SerializeField] private GameObject[] seals;
        [SerializeField] private ForestStoneGuardian[] waveOne;
        [SerializeField] private ForestStoneGuardian[] waveTwo;
        [SerializeField, Min(0f)] private float waveTwoDelay = 1.5f;
        [SerializeField, Min(1f)] private float resetWhenEmptySeconds = 6f;
        [SerializeField, Min(1f), Tooltip("When the fight starts, players still outside the plaza are pulled in onto a ring this far (m) from the centre, so nobody is locked out by the seals.")]
        private float gatherRingRadius = 3.5f;

        [Header("After the fight: the temple entrance leads to the boss room scene")]
        [SerializeField, Tooltip("Scene exit at the Medusa temple door. Armed only once both waves are cleared.")]
        private CerberusApproach.CerberusSceneExit templeEntrance;
        [SerializeField] private GameObject[] showWhenSealed = new GameObject[0];
        [SerializeField] private GameObject[] showWhenOpen = new GameObject[0];

        [Header("Seal sounds (every client)")]
        [SerializeField, Tooltip("3D loop on each seal while the plaza is sealed.")] private AudioClip sealHumSound;
        [SerializeField, Range(0f, 1f)] private float sealHumVolume = .5f;
        [SerializeField, Tooltip("Played at each seal when the seals lift.")] private AudioClip sealDispelSound;
        [SerializeField, Range(0f, 1f)] private float sealDispelVolume = .9f;
        private AudioSource[] sealHums;

        private readonly NetworkVariable<byte> phase = new NetworkVariable<byte>();
        private double emptySince = -1, waveOneClearedAt = -1;

        private Phase Current => (Phase)phase.Value;
        public Transform Center => center;
        public float Radius => radius;
        public bool IsCleared => Current == Phase.Cleared;
        private double Now => NetworkManager.ServerTime.Time;

        public override void OnNetworkSpawn()
        {
            phase.OnValueChanged += PhaseChanged;
            if (IsServer) phase.Value = (byte)Phase.Dormant;
            ApplySeals();
        }

        public override void OnNetworkDespawn() => phase.OnValueChanged -= PhaseChanged;

        private void PhaseChanged(byte previous, byte current)
        {
            ApplySeals();
            if (IsSealed((Phase)previous) && !IsSealed((Phase)current) && sealDispelSound && seals != null)
                foreach (var seal in seals) if (seal) GameSfx.PlayAt(sealDispelSound, seal.transform.position, sealDispelVolume, Random.Range(.95f, 1.05f), 3f, 35f);
        }

        private static bool IsSealed(Phase p) => p == Phase.WaveOne || p == Phase.WaveTwo;

        // A looping 3D hum parented under each seal, so it stops by itself when the seal is hidden.
        private void PlaySealHums()
        {
            if (!sealHumSound || seals == null) return;
            if (sealHums == null || sealHums.Length != seals.Length) sealHums = new AudioSource[seals.Length];
            for (int i = 0; i < seals.Length; i++)
            {
                if (!seals[i]) continue;
                if (!sealHums[i])
                {
                    var go = new GameObject("Seal Hum");
                    go.transform.SetParent(seals[i].transform, false);
                    var s = go.AddComponent<AudioSource>();
                    s.clip = sealHumSound; s.loop = true; s.playOnAwake = false;
                    s.spatialBlend = 1f; s.rolloffMode = AudioRolloffMode.Linear; s.minDistance = 2f; s.maxDistance = 22f; s.dopplerLevel = 0f;
                    sealHums[i] = s;
                }
                sealHums[i].volume = sealHumVolume;
                if (!sealHums[i].isPlaying) { sealHums[i].time = Random.Range(0f, sealHumSound.length * .9f); sealHums[i].Play(); }
            }
        }

        private void ApplySeals()
        {
            bool closed = IsSealed(Current);
            if (seals != null)
                foreach (var seal in seals) if (seal && seal.activeSelf != closed) seal.SetActive(closed);
            if (closed) PlaySealHums();

            // The temple door only takes everyone to the boss room after the guardians are beaten.
            bool cleared = Current == Phase.Cleared;
            if (templeEntrance) { if (cleared) templeEntrance.Arm(); else templeEntrance.Disarm(); }
            if (showWhenSealed != null) foreach (var g in showWhenSealed) if (g && g.activeSelf == cleared) g.SetActive(!cleared);
            if (showWhenOpen != null) foreach (var g in showWhenOpen) if (g && g.activeSelf != cleared) g.SetActive(cleared);
        }

        private void FixedUpdate()
        {
            if (!IsSpawned || !IsServer || !center || !guardianFight) return;
            bool anyInside = false, anyEntered = false;
            float sealLine = SealDistance();
            foreach (var client in NetworkManager.ConnectedClientsList)
            {
                if (!client.PlayerObject || !client.PlayerObject.TryGetComponent(out NetworkMousePlayer p) || !p.IsAlive) continue;
                Vector3 offset = p.transform.position - center.position;
                if (Mathf.Abs(offset.y) > 4f) continue;
                offset.y = 0f;
                if (offset.magnitude <= radius) anyInside = true;
                if (offset.magnitude <= triggerRadius) anyEntered = true;
                // Anywhere in the plaza between the two seal lines (minus the entrance strip) counts, wall edges included.
                if (offset.magnitude <= radius + .5f && Mathf.Abs(Vector3.Dot(offset, center.forward)) <= sealLine - entryDepth) anyEntered = true;
            }

            switch (Current)
            {
                case Phase.Dormant:
                    if (anyEntered) Begin();
                    return;
                case Phase.WaveOne:
                    if (AllDefeated(waveOne))
                    {
                        if (waveOneClearedAt < 0) waveOneClearedAt = Now;
                        else if (Now - waveOneClearedAt >= waveTwoDelay)
                        {
                            if (waveTwo == null || waveTwo.Length == 0) { phase.Value = (byte)Phase.Cleared; return; }
                            foreach (var g in waveTwo) if (g) g.WakeUp();
                            phase.Value = (byte)Phase.WaveTwo;
                        }
                    }
                    break;
                case Phase.WaveTwo:
                    if (AllDefeated(waveTwo)) { phase.Value = (byte)Phase.Cleared; return; }
                    break;
                default:
                    return;
            }

            if (anyInside) emptySince = -1;
            else if (emptySince < 0) emptySince = Now;
            else if (Now - emptySince >= resetWhenEmptySeconds) ResetArena();
        }

        // Distance from the centre to the seals along the bridge (the plaza entrances); falls back to the radius.
        private float SealDistance()
        {
            float d = 0f;
            if (seals != null)
                foreach (var seal in seals)
                    if (seal) d = Mathf.Max(d, Mathf.Abs(Vector3.Dot(seal.transform.position - center.position, center.forward)));
            return d > 1f ? d : radius;
        }

        private void Begin()
        {
            emptySince = -1; waveOneClearedAt = -1;
            foreach (var g in waveOne) if (g) g.WakeUp();
            phase.Value = (byte)Phase.WaveOne;
            GatherOutsidePlayers();
        }

        // Height of the player root above the floor, matching the scene's spawn points.
        private const float PlayerRootHeight = 1.5f;

        // Multiplayer: the seals close as soon as one mouse walks in. Everyone else (alive) who is not inside the plaza
        // is moved onto a ring around the centre, facing it, so the whole party fights together instead of being locked out.
        private void GatherOutsidePlayers()
        {
            var outside = new System.Collections.Generic.List<MouseOwnerNetworkTransform>();
            foreach (var client in NetworkManager.ConnectedClientsList)
            {
                if (!client.PlayerObject || !client.PlayerObject.TryGetComponent(out NetworkMousePlayer p) || !p.IsAlive) continue;
                Vector3 offset = p.transform.position - center.position;
                bool inside = Mathf.Abs(offset.y) <= 4f && new Vector2(offset.x, offset.z).magnitude <= radius;
                if (inside || !client.PlayerObject.TryGetComponent(out MouseOwnerNetworkTransform sync)) continue;
                outside.Add(sync);
            }
            if (outside.Count == 0) return;

            float ring = Mathf.Min(gatherRingRadius, radius - 1f);
            for (int i = 0; i < outside.Count; i++)
            {
                // Spread evenly, starting across the bridge axis (away from the two seal lines).
                float angle = 90f + 360f * i / outside.Count;
                Vector3 dir = Quaternion.AngleAxis(angle, Vector3.up) * Vector3.ProjectOnPlane(center.forward, Vector3.up).normalized;
                if (dir.sqrMagnitude < .01f) dir = Vector3.right;
                Vector3 spot = center.position + dir * ring;
                // Slide toward the centre until the spot is clear of guardians and props.
                for (float r = ring; r >= 0f; r -= .75f)
                {
                    spot = center.position + dir * r;
                    if (Physics.Raycast(spot + Vector3.up * 3f, Vector3.down, out RaycastHit hit, 10f, ~0, QueryTriggerInteraction.Ignore))
                        spot.y = hit.point.y;
                    if (!Physics.CheckCapsule(spot + Vector3.up * .45f, spot + Vector3.up * 1.4f, .3f, ~0, QueryTriggerInteraction.Ignore)) break;
                }
                Vector3 look = Vector3.ProjectOnPlane(center.position - spot, Vector3.up);
                Quaternion facing = look.sqrMagnitude > .01f ? Quaternion.LookRotation(look, Vector3.up) : Quaternion.LookRotation(-dir, Vector3.up);
                outside[i].MoveToSceneSpawnRpc(spot + Vector3.up * PlayerRootHeight, facing);
            }
        }

        /// <summary>Server only: treats the plaza as cleared (seals lift, temple door armed) on every client. Used by the solo test shortcut.</summary>
        public void ForceClearOnServer()
        {
            if (!IsSpawned || !IsServer) return;
            emptySince = -1; waveOneClearedAt = -1;
            phase.Value = (byte)Phase.Cleared;
        }

        private void ResetArena()
        {
            emptySince = -1; waveOneClearedAt = -1;
            if (waveOne != null) foreach (var g in waveOne) if (g) g.ResetGuardian();
            if (waveTwo != null) foreach (var g in waveTwo) if (g) g.ResetGuardian();
            phase.Value = (byte)Phase.Dormant;
        }

        private static bool AllDefeated(ForestStoneGuardian[] wave)
        {
            if (wave == null) return true;
            foreach (var g in wave) if (g && !g.IsDefeated) return false;
            return true;
        }
    }
}
