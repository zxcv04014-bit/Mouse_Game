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
        [SerializeField, Tooltip("Stone door grinding open (corridor end) and shut again behind the party at the intro. Every client.")]
        private AudioClip doorSound;
        [SerializeField, Range(0f, 1f)] private float doorVolume = .9f;
        [SerializeField, Tooltip("A corridor candle stand catching fire as the party walks past it. Every client.")]
        private AudioClip candleIgniteSound;
        [SerializeField, Range(0f, 1f)] private float candleIgniteVolume = .7f;
        private bool heardDoorOpen, heardDoorClose, doorStateSeen;

        private readonly NetworkVariable<int> litStations = new NetworkVariable<int>();
        private readonly NetworkVariable<bool> encounterStarted = new NetworkVariable<bool>();
        private readonly NetworkVariable<double> doorOpenedAt = new NetworkVariable<double>(-1);
        private readonly NetworkVariable<double> introStartedAt = new NetworkVariable<double>(-1);
        private const float DoorCloseSeconds = 1.35f;
        [Header("Boss introduction")]
        [SerializeField, Min(0f)] private float revealSeconds = 2.8f;
        [SerializeField, Range(.1f, 1f)] private float introRoomLight = .45f;
        [SerializeField, Range(.1f, 1f)] private float introBossLight = .72f;
        [SerializeField, Min(.1f)] private float restoreLightSeconds = .85f;
        [SerializeField] private string introTitle = "메두사";
        [SerializeField] private string introSubtitle = "석화의 시선을 지닌 신전의 여왕";
        private const float CloseUpSeconds = 2.45f;
        private readonly List<(Light light, float original, float introScale)> roomLights = new();
        private GUIStyle introTitleStyle, introSubtitleStyle;
        private bool roomLightingRestored;
        private Transform closeUpHead;
        private Transform revealTail;
        private float IntroElapsed => IsSpawned && introStartedAt.Value >= 0
            ? (float)(NetworkManager.ServerTime.Time - introStartedAt.Value) : -1f;

        public static MedusaApproach Active { get; private set; }
        public float CloseUpTime => IntroElapsed - DoorCloseSeconds - revealSeconds;
        public bool IsCloseUp => CloseUpTime >= 0f && CloseUpTime < CloseUpSeconds;
        public bool IsIntroPlaying => IntroElapsed >= 0f && CloseUpTime < CloseUpSeconds;

        private const float DoorOpenSeconds = 1.65f;
        private Light[][] stationLights;
        private float[][] peakIntensities;
        private int visibleStations;
        private readonly HashSet<NetworkObject> playersSeenAtEntrance = new HashSet<NetworkObject>();

        public bool EncounterStarted => IsSpawned && encounterStarted.Value;
        /// <summary>Server only: starts the fight without the corridor and entrance cutscene (test cheat).</summary>
        public void ServerSkipToFight() { if (IsServer) encounterStarted.Value = true; }

        public bool IsInArena(Vector3 position)
        {
            return corridor.InverseTransformPoint(position).z >=
                corridor.InverseTransformPoint(arenaThreshold.position).z;
        }

        public void GetArenaRespawn(int slot, out Vector3 position, out Quaternion rotation)
        {
            Vector3 forward = Vector3.ProjectOnPlane(corridor.forward, Vector3.up).normalized;
            position = arenaThreshold.position + forward * 2.5f + corridor.right * ((slot % 3 - 1) * 1.15f);
            if (Physics.Raycast(position + Vector3.up * 3f, Vector3.down, out var floor, 8f,
                ~0, QueryTriggerInteraction.Ignore))
                position.y = floor.point.y + .9f;
            rotation = Quaternion.LookRotation(forward);
        }

        public override void OnNetworkSpawn()
        {
            Active = this;
            playersSeenAtEntrance.Clear();
            var animator = GetComponentInChildren<Animator>();
            if (animator)
                foreach (var bone in animator.GetComponentsInChildren<Transform>())
                {
                    if (bone.name == "Head") closeUpHead = bone;
                    else if (bone.name == "Tail05") revealTail = bone;
                }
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
            roomLightingRestored = false;
            if (IsClient)
            {
                CacheRoomLights();
                UpdateRoomLighting();
            }
        }

        public override void OnNetworkDespawn()
        {
            RestoreRoomLights();
            if (Active == this) Active = null;
        }

        private void CacheRoomLights()
        {
            roomLights.Clear();
            var candles = new HashSet<Light>();
            foreach (var station in stationLights)
                foreach (var light in station) candles.Add(light);

            foreach (var root in gameObject.scene.GetRootGameObjects())
                foreach (var light in root.GetComponentsInChildren<Light>(true))
                {
                    if (candles.Contains(light) || light.transform.IsChildOf(transform)) continue;
                    bool bossFill = light.name == "Medusa Boss Spot" || light.name == "Medusa Face Fill";
                    roomLights.Add((light, light.intensity, bossFill ? introBossLight : introRoomLight));
                }
        }

        private void UpdateRoomLighting()
        {
            float recovery = Mathf.SmoothStep(0f, 1f,
                (CloseUpTime - CloseUpSeconds) / Mathf.Max(.1f, restoreLightSeconds));
            foreach (var entry in roomLights)
                if (entry.light) entry.light.intensity = entry.original * Mathf.Lerp(entry.introScale, 1f, recovery);
            roomLightingRestored = recovery >= 1f;
        }

        private void RestoreRoomLights()
        {
            foreach (var entry in roomLights)
                if (entry.light) entry.light.intensity = entry.original;
            roomLights.Clear();
        }

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint || !IsClient || !IsCloseUp || !closeUpHead) return;
            var local = NetworkManager.LocalClient?.PlayerObject;
            if (!local || local.gameObject.scene != gameObject.scene) return;

            float t = CloseUpTime;
            float alpha = Mathf.SmoothStep(0f, 1f, (t - .45f) / .35f) *
                (1f - Mathf.SmoothStep(0f, 1f, (t - 1.95f) / .5f));
            if (alpha <= 0f) return;
            introTitleStyle ??= new GUIStyle(GUI.skin.label) { font = MouseUiFont.Shared,
                alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
            introSubtitleStyle ??= new GUIStyle(GUI.skin.label) { font = MouseUiFont.Shared, alignment = TextAnchor.MiddleCenter };
            introTitleStyle.fontSize = Mathf.Max(20, Mathf.RoundToInt(Screen.height * .055f));
            introSubtitleStyle.fontSize = Mathf.Max(12, Mathf.RoundToInt(Screen.height * .025f));
            DrawIntroLabel(new Rect(0f, Screen.height * .72f, Screen.width, Screen.height * .085f),
                introTitle, introTitleStyle, new Color(1f, .9f, .75f, alpha));
            DrawIntroLabel(new Rect(0f, Screen.height * .80f, Screen.width, Screen.height * .045f),
                introSubtitle, introSubtitleStyle, new Color(.95f, .55f, .35f, alpha));
        }

        private static void DrawIntroLabel(Rect rect, string label, GUIStyle style, Color color)
        {
            style.normal.textColor = new Color(.07f, .04f, .03f, color.a * .9f);
            GUI.Label(new Rect(rect.x + 2f, rect.y + 2f, rect.width, rect.height), label, style);
            style.normal.textColor = color;
            GUI.Label(rect, label, style);
        }

        public bool TryGetIntroCamera(out Vector3 position, out Quaternion rotation, out float fieldOfView)
        {
            position = default;
            rotation = Quaternion.identity;
            fieldOfView = 43f;
            var outro = MedusaGazeEncounter.Instance;
            if (outro && outro.gameObject.scene == gameObject.scene &&
                outro.TryGetOutroCamera(out position, out rotation, out fieldOfView)) return true;
            if (!IsIntroPlaying || IntroElapsed < DoorCloseSeconds || !closeUpHead) return false;

            Vector3 face = closeUpHead.position + Vector3.up * .29f;
            Vector3 closePosition = face + transform.forward * 4.55f +
                transform.right * .62f - Vector3.up * .25f;
            if (!IsCloseUp && revealSeconds > 0f)
            {
                // Opens straight on her face (no pan up the tail): a slow dolly in from a medium shot of her head
                // and shoulders, ending where the close-up starts.
                float rise = Mathf.SmoothStep(0f, 1f, (IntroElapsed - DoorCloseSeconds) / revealSeconds);
                Vector3 start = face + transform.forward * 5.7f + transform.right * 1.2f - Vector3.up * .4f;
                position = Vector3.Lerp(start, closePosition, rise);
                Vector3 focus = Vector3.Lerp(face - Vector3.up * .45f, face, rise);
                rotation = Quaternion.LookRotation(focus - position);
                fieldOfView = Mathf.Lerp(46f, 43f, rise);
                return true;
            }

            float pushIn = Mathf.SmoothStep(0f, 1f, CloseUpTime / CloseUpSeconds);
            position = face + transform.forward * Mathf.Lerp(4.55f, 3.4f, pushIn) +
                transform.right * Mathf.Lerp(.62f, .17f, pushIn) - Vector3.up * .25f;
            rotation = Quaternion.LookRotation(face - position);
            return true;
        }

        /// <summary>The corridor door's grinding sound, for other scripted doors in this room.</summary>
        public void PlayStoneDoorSound(Vector3 at) =>
            GameSfx.PlayAt(doorSound, at, doorVolume, Random.Range(.88f, .95f), 4f, 45f);

        private float DoorProgress() => doorOpenedAt.Value < 0d
            ? 0f
            : Mathf.Clamp01((float)((NetworkManager.ServerTime.Time - doorOpenedAt.Value) / DoorOpenSeconds));

        // Plays when the synced door times change; the first frame only records the state, so joiners hear nothing old.
        private void UpdateDoorSound()
        {
            bool opened = doorOpenedAt.Value >= 0d, closing = introStartedAt.Value >= 0d;
            if (!doorStateSeen) { doorStateSeen = true; heardDoorOpen = opened; heardDoorClose = closing; return; }
            if (opened == heardDoorOpen && closing == heardDoorClose) return;
            bool play = (opened && !heardDoorOpen) || (closing && !heardDoorClose);
            heardDoorOpen = opened; heardDoorClose = closing;
            if (play && leftDoor && rightDoor)
                GameSfx.PlayAt(doorSound, (leftDoor.position + rightDoor.position) * .5f + Vector3.up * 1.5f, doorVolume,
                    Random.Range(.95f, 1.05f), 4f, 40f);
        }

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

            if (IsClient && !roomLightingRestored) UpdateRoomLighting();

            UpdateDoorSound();
            float doorProgress = DoorProgress();
            if (introStartedAt.Value >= 0d)
                doorProgress = 1f - Mathf.Clamp01((float)(NetworkManager.ServerTime.Time - introStartedAt.Value) / DoorCloseSeconds);
            float angle = Mathf.SmoothStep(0f, 87f, doorProgress);
            leftDoor.localRotation = Quaternion.Euler(0f, -angle, 0f);
            rightDoor.localRotation = Quaternion.Euler(0f, angle, 0f);
            closedDoorBlocker.enabled = introStartedAt.Value >= 0d ? doorProgress < .15f : doorProgress < .85f;

            while (visibleStations < litStations.Value)
            {
                var station = candleStations[visibleStations++];
                station.gameObject.SetActive(true);
                GameSfx.PlayAt(candleIgniteSound, station.position + Vector3.up * 1.2f, candleIgniteVolume, Random.Range(.94f, 1.06f));
            }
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
