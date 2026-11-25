using Unity.Netcode;
using UnityEngine;

namespace ForestTemple
{
    // Battle bridge plaza: stepping onto the medallion at the plaza centre seals both bridge entrances
    // and wakes the stone guardians, two first, then the big one. Clearing both waves lifts the seals for good.
    // If nobody alive is left inside the plaza for a while, everything resets (seals open, guardians back on their spots).
    [DisallowMultipleComponent, RequireComponent(typeof(NetworkObject))]
    public sealed class ForestGuardianArena : NetworkBehaviour
    {
        private enum Phase : byte { Dormant, WaveOne, WaveTwo, Cleared }

        [SerializeField] private Transform center;
        [SerializeField, Min(2f)] private float radius = 7f;
        [SerializeField, Min(.5f), Tooltip("Stepping this close to the centre medallion starts the fight.")]
        private float triggerRadius = 2.4f;
        [SerializeField] private GameObject[] seals;
        [SerializeField] private ForestStoneGuardian[] waveOne;
        [SerializeField] private ForestStoneGuardian[] waveTwo;
        [SerializeField, Min(0f)] private float waveTwoDelay = 1.5f;
        [SerializeField, Min(1f)] private float resetWhenEmptySeconds = 6f;

        private readonly NetworkVariable<byte> phase = new NetworkVariable<byte>();
        private double emptySince = -1, waveOneClearedAt = -1;

        private Phase Current => (Phase)phase.Value;
        private double Now => NetworkManager.ServerTime.Time;

        public override void OnNetworkSpawn()
        {
            phase.OnValueChanged += PhaseChanged;
            if (IsServer) phase.Value = (byte)Phase.Dormant;
            ApplySeals();
        }

        public override void OnNetworkDespawn() => phase.OnValueChanged -= PhaseChanged;

        private void PhaseChanged(byte previous, byte current) => ApplySeals();

        private void ApplySeals()
        {
            bool closed = Current == Phase.WaveOne || Current == Phase.WaveTwo;
            if (seals == null) return;
            foreach (var seal in seals) if (seal && seal.activeSelf != closed) seal.SetActive(closed);
        }

        private void FixedUpdate()
        {
            if (!IsSpawned || !IsServer || !center) return;
            bool anyInside = false, anyOnMedallion = false;
            foreach (var client in NetworkManager.ConnectedClientsList)
            {
                if (!client.PlayerObject || !client.PlayerObject.TryGetComponent(out NetworkMousePlayer p) || !p.IsAlive) continue;
                Vector3 offset = p.transform.position - center.position;
                if (Mathf.Abs(offset.y) > 4f) continue;
                offset.y = 0f;
                if (offset.magnitude <= radius) anyInside = true;
                if (offset.magnitude <= triggerRadius) anyOnMedallion = true;
            }

            switch (Current)
            {
                case Phase.Dormant:
                    if (anyOnMedallion) Begin();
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

        private void Begin()
        {
            emptySince = -1; waveOneClearedAt = -1;
            foreach (var g in waveOne) if (g) g.WakeUp();
            phase.Value = (byte)Phase.WaveOne;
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
