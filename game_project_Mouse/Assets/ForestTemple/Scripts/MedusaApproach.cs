using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace ForestTemple
{
    [RequireComponent(typeof(NetworkObject))]
    public sealed class MedusaApproach : NetworkBehaviour
    {
        [SerializeField] private Transform corridor;
        [SerializeField] private Transform[] candleStations;
        [SerializeField] private Transform arenaThreshold;
        [SerializeField] private Transform leftDoor;
        [SerializeField] private Transform rightDoor;
        [SerializeField] private Collider closedDoorBlocker;
        [SerializeField] private float halfWidth = 4.7f;

        private readonly NetworkVariable<int> litStations = new NetworkVariable<int>();
        private readonly NetworkVariable<bool> encounterStarted = new NetworkVariable<bool>();
        private readonly NetworkVariable<double> doorOpenedAt = new NetworkVariable<double>(-1);
        private readonly NetworkVariable<double> introStartedAt = new NetworkVariable<double>(-1);
        private const float DoorCloseSeconds = 1.35f;
        private const float CloseUpSeconds = 2.45f;
        private Transform closeUpHead;

        public static MedusaApproach Active { get; private set; }
        public float CloseUpTime => IsSpawned && introStartedAt.Value >= 0
            ? (float)(NetworkManager.ServerTime.Time - introStartedAt.Value) - DoorCloseSeconds : -1f;
        public bool IsCloseUp => CloseUpTime >= 0f && CloseUpTime < CloseUpSeconds;
        public bool IsIntroPlaying => IsSpawned && introStartedAt.Value >= 0 &&
            NetworkManager.ServerTime.Time - introStartedAt.Value < DoorCloseSeconds + CloseUpSeconds;

        private const float DoorOpenSeconds = 1.65f;
        private Light[][] stationLights;
        private float[][] peakIntensities;
        private int visibleStations;
        private readonly HashSet<NetworkObject> playersSeenAtEntrance = new HashSet<NetworkObject>();

        public bool EncounterStarted => IsSpawned && encounterStarted.Value;

        public bool IsInArena(Vector3 position)
        {
            return corridor.InverseTransformPoint(position).z >=
                corridor.InverseTransformPoint(arenaThreshold.position).z;
        }

        public override void OnNetworkSpawn()
        {
            Active = this;
            playersSeenAtEntrance.Clear();
            var animator = GetComponentInChildren<Animator>();
            if (animator)
                foreach (var bone in animator.GetComponentsInChildren<Transform>())
                    if (bone.name == "Head") { closeUpHead = bone; break; }
            stationLights = new Light[candleStations.Length][];
            peakIntensities = new float[candleStations.Length][];
            for (int i = 0; i < candleStations.Length; i++)
            {
                stationLights[i] = candleStations[i].GetComponentsInChildren<Light>(true);
                peakIntensities[i] = new float[stationLights[i].Length];
                for (int j = 0; j < stationLights[i].Length; j++)
                {
                    peakIntensities[i][j] = stationLights[i][j].intensity;
                    stationLights[i][j].intensity = 0f;
                }
            }
            visibleStations = 0;
        }

        public override void OnNetworkDespawn()
        {
            if (Active == this) Active = null;
        }

        public bool TryGetCloseUp(out Vector3 position, out Quaternion rotation)
        {
            position = default;
            rotation = Quaternion.identity;
            if (!IsCloseUp || !closeUpHead) return false;
            float pushIn = Mathf.SmoothStep(0f, 1f, CloseUpTime / CloseUpSeconds);
            Vector3 focus = closeUpHead.position + Vector3.up * .29f;
            position = focus + transform.forward * Mathf.Lerp(4.55f, 3.4f, pushIn) +
                       transform.right * Mathf.Lerp(.62f, .17f, pushIn) - Vector3.up * .25f;
            rotation = Quaternion.LookRotation(focus - position);
            return true;
        }

        private float DoorProgress() => doorOpenedAt.Value < 0d
            ? 0f
            : Mathf.Clamp01((float)((NetworkManager.ServerTime.Time - doorOpenedAt.Value) / DoorOpenSeconds));

        private void Update()
        {
            if (!IsSpawned) return;
            if (IsServer && !encounterStarted.Value)
            {
                int next = litStations.Value;
                bool anyPlayer = false;
                bool everyoneInside = true;
                foreach (var client in NetworkManager.ConnectedClientsList)
                {
                    var player = client.PlayerObject;
                    if (!player || !player.TryGetComponent(out NetworkMousePlayer mouse) || !mouse.IsAlive) continue;
                    anyPlayer = true;
                    if (player.gameObject.scene != gameObject.scene)
                    {
                        everyoneInside = false;
                        continue;
                    }

                    Vector3 position = corridor.InverseTransformPoint(player.transform.position);
                    bool withinCorridor = Mathf.Abs(position.x) <= halfWidth && position.y >= -1f && position.y <= 4f;
                    // A transferred player can briefly retain their previous scene's position.
                    // Count their progress only after seeing them at the corridor spawn.
                    float firstStationZ = corridor.InverseTransformPoint(candleStations[0].position).z;
                    if (withinCorridor && position.z >= firstStationZ - 6f && position.z <= firstStationZ - 1.3f)
                        playersSeenAtEntrance.Add(player);

                    if (!playersSeenAtEntrance.Contains(player))
                    {
                        everyoneInside = false;
                        continue;
                    }
                    if (!IsInArena(player.transform.position)) everyoneInside = false;
                    if (!withinCorridor) continue;
                    while (next < candleStations.Length &&
                           position.z >= corridor.InverseTransformPoint(candleStations[next].position).z - 1.3f)
                        next++;
                    if (doorOpenedAt.Value < 0 && position.z >= -2.5f)
                        doorOpenedAt.Value = NetworkManager.ServerTime.Time;
                }
                litStations.Value = next;
                if (introStartedAt.Value < 0d && anyPlayer && everyoneInside && DoorProgress() >= 1f)
                    introStartedAt.Value = NetworkManager.ServerTime.Time;
                if (introStartedAt.Value >= 0d && !IsIntroPlaying)
                    encounterStarted.Value = true;
            }

            float doorProgress = DoorProgress();
            if (introStartedAt.Value >= 0d)
                doorProgress = 1f - Mathf.Clamp01((float)(NetworkManager.ServerTime.Time - introStartedAt.Value) / DoorCloseSeconds);
            float angle = Mathf.SmoothStep(0f, 87f, doorProgress);
            leftDoor.localRotation = Quaternion.Euler(0f, -angle, 0f);
            rightDoor.localRotation = Quaternion.Euler(0f, angle, 0f);
            closedDoorBlocker.enabled = introStartedAt.Value >= 0d ? doorProgress < .15f : doorProgress < .85f;

            while (visibleStations < litStations.Value)
                candleStations[visibleStations++].gameObject.SetActive(true);
            for (int i = 0; i < visibleStations; i++)
                for (int j = 0; j < stationLights[i].Length; j++)
                {
                    var light = stationLights[i][j];
                    float peak = peakIntensities[i][j];
                    light.intensity = Mathf.MoveTowards(light.intensity, peak, Time.deltaTime * peak * 2.8f);
                }
        }
    }
}
