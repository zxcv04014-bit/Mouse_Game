using Unity.Netcode;
using UnityEngine;

namespace CerberusBossRoom
{
    /// <summary>
    /// Bell room: one mouse holds [E] at the handwheel to wind the winch while the others stand on the
    /// bronze timing pads. When the winch is fully wound the bell rings and the key drops.
    /// Required pad players = min(padPlayersRequired, players - 1), so a solo test needs no pads.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CerberusBellPuzzle : NetworkBehaviour
    {
        [SerializeField] private CerberusKeyRing ring;
        [SerializeField] private int keyIndex = 2;
        [SerializeField] private Transform handwheel, winchDrum, bell;
        [SerializeField, Tooltip("Wheel/drum spin axis in world space.")] private Vector3 spinAxis = Vector3.right;
        [SerializeField] private Vector3[] padCenters = new Vector3[0];
        [SerializeField, Min(.2f)] private float padHalfSize = 1.4f;
        [SerializeField, Min(0)] private int padPlayersRequired = 2;
        [SerializeField, Min(.5f)] private float windSeconds = 4f, wheelReach = 2.4f;
        [SerializeField, Min(1f)] private float hintDistance = 18f;

        private readonly NetworkVariable<float> progress = new NetworkVariable<float>();
        private readonly NetworkVariable<int> padsOccupied = new NetworkVariable<int>();
        private readonly NetworkVariable<int> padsNeeded = new NetworkVariable<int>();
        private Quaternion wheelBase, drumBase, bellBase;
        private ulong holder = ulong.MaxValue; private float holderSeen, nextHoldSend, ringAt = -100f;
        private bool localHolding;
        private AudioSource audioSrc;

        private bool Solved => ring && ring.IsSolved(keyIndex);

        private void Awake()
        {
            if (handwheel) wheelBase = handwheel.rotation;
            if (winchDrum) drumBase = winchDrum.rotation;
            if (bell) bellBase = bell.rotation;
            if (bell)
            {
                audioSrc = bell.gameObject.AddComponent<AudioSource>();
                audioSrc.spatialBlend = 1f; audioSrc.minDistance = 8f; audioSrc.maxDistance = 90f; audioSrc.playOnAwake = false;
                audioSrc.clip = MakeBellClip();
            }
        }

        public override void OnNetworkSpawn() { if (ring) ring.Solved += OnRingSolved; }
        public override void OnNetworkDespawn() { if (ring) ring.Solved -= OnRingSolved; }
        private void OnRingSolved(int i) { if (i == keyIndex) { ringAt = Time.time; if (audioSrc) audioSrc.Play(); } }

        private void Update()
        {
            float p = Solved ? 1f : progress.Value;
            if (handwheel) handwheel.rotation = Quaternion.AngleAxis(p * 720f, spinAxis) * wheelBase;
            if (winchDrum) winchDrum.rotation = Quaternion.AngleAxis(-p * 540f, spinAxis) * drumBase;
            if (bell)
            {
                float since = Time.time - ringAt;
                float amp = since < 12f ? 22f * Mathf.Exp(-since * .35f) : p * 4f;
                bell.rotation = Quaternion.AngleAxis(Mathf.Sin(Time.time * 2.6f) * amp, Vector3.forward) * bellBase;
            }

            if (!IsSpawned) return;
            // local holder -> server
            bool near = handwheel && CerberusPuzzleUtil.LocalNear(handwheel.position, wheelReach, 3f);
            bool hold = !Solved && near && CerberusPuzzleUtil.InteractHeld;
            if (hold && Time.unscaledTime >= nextHoldSend) { nextHoldSend = Time.unscaledTime + .2f; HoldRpc(true); }
            if (!hold && localHolding) HoldRpc(false);
            localHolding = hold;

            if (!IsServer || Solved) return;
            int players = CerberusPuzzleUtil.PlayerCount();
            int need = Mathf.Min(padPlayersRequired, Mathf.Max(0, players - 1));
            int onPads = 0;
            foreach (var c in NetworkManager.ConnectedClients.Values)
            {
                if (!c.PlayerObject || c.ClientId == holder) continue;
                Vector3 pos = c.PlayerObject.transform.position;
                foreach (var pad in padCenters)
                    if (Mathf.Abs(pos.x - pad.x) <= padHalfSize && Mathf.Abs(pos.z - pad.z) <= padHalfSize && Mathf.Abs(pos.y - pad.y) < 1.5f) { onPads++; break; }
            }
            if (padsOccupied.Value != onPads) padsOccupied.Value = onPads;
            if (padsNeeded.Value != need) padsNeeded.Value = need;
            bool winding = holder != ulong.MaxValue && Time.time - holderSeen < .5f && onPads >= need;
            float v = Mathf.Clamp01(progress.Value + (winding ? Time.deltaTime / windSeconds : -Time.deltaTime / (windSeconds * 2f)));
            if (!Mathf.Approximately(v, progress.Value)) progress.Value = v;
            if (v >= 1f) ring.ServerSolve(keyIndex);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void HoldRpc(bool holding, RpcParams rpc = default)
        {
            ulong id = rpc.Receive.SenderClientId;
            if (!holding) { if (holder == id) holder = ulong.MaxValue; return; }
            if (!NetworkManager.ConnectedClients.TryGetValue(id, out var c) || !c.PlayerObject || !handwheel) return;
            if (CerberusPuzzleUtil.FlatDistance(c.PlayerObject.transform.position, handwheel.position) > wheelReach + 1f) return;
            if (holder == ulong.MaxValue || holder == id || Time.time - holderSeen > .5f) { holder = id; holderSeen = Time.time; }
        }

        private void OnGUI()
        {
            if (!IsSpawned || Solved || !handwheel || !CerberusPuzzleUtil.LocalNear(handwheel.position, hintDistance, 6f)) return;
            int need = padsNeeded.Value;
            string pads = need > 0 ? "  (발판 " + Mathf.Min(padsOccupied.Value, need) + " / " + need + ")" : "";
            if (CerberusPuzzleUtil.LocalNear(handwheel.position, wheelReach, 3f))
                CerberusPuzzleUtil.Prompt("[E] 길게 눌러 핸들 감기  " + Mathf.RoundToInt(progress.Value * 100f) + "%" + pads);
            else
                CerberusPuzzleUtil.Prompt(need > 0
                    ? "한 명은 핸들을 [E] 길게 감고, 나머지는 바닥의 청동 원판 위에 서세요" + pads
                    : "핸들 앞에서 [E]를 길게 눌러 종을 끌어올리세요");
        }

        private static AudioClip MakeBellClip()
        {
            const int rate = 44100; float len = 5f; int n = (int)(rate * len);
            var data = new float[n];
            float[] partials = { 1f, 2.0f, 2.4f, 3.0f, 4.2f, 5.4f }; float[] amps = { .5f, .35f, .25f, .2f, .12f, .08f };
            const float baseHz = 196f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)rate, s = 0f;
                for (int k = 0; k < partials.Length; k++) s += amps[k] * Mathf.Sin(2f * Mathf.PI * baseHz * partials[k] * t) * Mathf.Exp(-t * (0.6f + k * .5f));
                data[i] = s * Mathf.Min(1f, t * 400f) * .5f;
            }
            var clip = AudioClip.Create("CerberusBell", n, 1, rate, false); clip.SetData(data, 0); return clip;
        }

        [ContextMenu("Test: solve bell room (host)")]
        private void TestSolve() { if (IsServer && ring) ring.ServerSolve(keyIndex); }
    }
}
