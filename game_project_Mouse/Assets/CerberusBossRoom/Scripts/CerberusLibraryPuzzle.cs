using Unity.Netcode;
using UnityEngine;

namespace CerberusBossRoom
{
    /// <summary>
    /// Library: turn the two rotating bookcases ([E], 90 degrees per press) until both show their back,
    /// then pull the lever ([E]). Wrong orientation: the lever springs back.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CerberusLibraryPuzzle : NetworkBehaviour
    {
        [SerializeField] private CerberusKeyRing ring;
        [SerializeField] private int keyIndex = 1;
        [SerializeField] private Transform[] cases = new Transform[2];
        [SerializeField, Tooltip("Target quarter turns per case (0-3). 2 = turned around (back side out).")]
        private int[] targetSteps = { 2, 2 };
        [SerializeField] private Transform lever;
        [SerializeField, Tooltip("Lever pivot axis in world space.")] private Vector3 leverAxis = Vector3.right;
        [SerializeField] private float leverPullAngle = 55f;
        [SerializeField, Min(.5f)] private float caseReach = 3.2f, leverReach = 2.2f;
        [SerializeField, Min(1f)] private float hintDistance = 18f;

        private readonly NetworkVariable<int> steps = new NetworkVariable<int>();     // 2 bits per case
        private readonly NetworkVariable<int> pulls = new NetworkVariable<int>();
        private Quaternion[] caseBase; private float[] caseAngle;
        private Quaternion leverBase; private float leverT, lastPullTime = -10f, failUntil;

        private bool Solved => ring && ring.IsSolved(keyIndex);
        private int Step(int v, int i) => (v >> (i * 2)) & 3;

        private void Awake()
        {
            caseBase = new Quaternion[cases.Length]; caseAngle = new float[cases.Length];
            for (int i = 0; i < cases.Length; i++) if (cases[i]) caseBase[i] = cases[i].rotation;
            if (lever) leverBase = lever.rotation;
        }

        public override void OnNetworkSpawn()
        {
            pulls.OnValueChanged += (a, b) =>
            {
                lastPullTime = Time.time; if (!Matches(steps.Value)) failUntil = Time.time + 3f;
                if (lever) GameSfx.Play("SFX_Lever", lever.position, .9f, Random.Range(.95f, 1.05f), 2f, 25f);
            };
        }

        private bool Matches(int v)
        {
            for (int i = 0; i < cases.Length; i++) if (Step(v, i) != (i < targetSteps.Length ? targetSteps[i] & 3 : 0)) return false;
            return true;
        }

        private Vector3 CaseCenter(int i)
        {
            var r = cases[i] ? cases[i].GetComponentInChildren<Renderer>() : null;
            return r ? r.bounds.center : cases[i].position;
        }

        private void Update()
        {
            // visuals on every peer
            for (int i = 0; i < cases.Length; i++)
            {
                if (!cases[i]) continue;
                caseAngle[i] = Mathf.MoveTowardsAngle(caseAngle[i], 90f * Step(steps.Value, i), 120f * Time.deltaTime);
                cases[i].rotation = Quaternion.AngleAxis(caseAngle[i], Vector3.up) * caseBase[i];
            }
            if (lever)
            {
                float since = Time.time - lastPullTime;
                float target = Solved ? 1f : since < .5f ? 1f : 0f;
                leverT = Mathf.MoveTowards(leverT, target, Time.deltaTime * 3f);
                lever.rotation = Quaternion.AngleAxis(leverPullAngle * Mathf.SmoothStep(0f, 1f, leverT), leverAxis) * leverBase;
            }

            if (!IsSpawned || Solved) return;
            if (CerberusPuzzleUtil.InteractPressed)
            {
                int best = -1; float bestD = float.MaxValue; var me = CerberusPuzzleUtil.LocalPlayer;
                if (me)
                {
                    for (int i = 0; i < cases.Length; i++)
                    {
                        if (!cases[i]) continue;
                        float d = CerberusPuzzleUtil.FlatDistance(me.position, CaseCenter(i));
                        if (d <= caseReach && d < bestD) { best = i; bestD = d; }
                    }
                    if (lever && CerberusPuzzleUtil.FlatDistance(me.position, lever.position) <= leverReach) PullRpc();
                    else if (best >= 0) TurnRpc(best);
                }
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void TurnRpc(int index, RpcParams rpc = default)
        {
            if (Solved || index < 0 || index >= cases.Length || !SenderNear(rpc, CaseCenter(index), caseReach + 1f)) return;
            int s = (Step(steps.Value, index) + 1) & 3;
            steps.Value = (steps.Value & ~(3 << (index * 2))) | (s << (index * 2));
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void PullRpc(RpcParams rpc = default)
        {
            if (Solved || !lever || !SenderNear(rpc, lever.position, leverReach + 1f)) return;
            pulls.Value++;
            if (Matches(steps.Value)) ring.ServerSolve(keyIndex);
        }

        private bool SenderNear(RpcParams rpc, Vector3 point, float radius)
        {
            if (!NetworkManager.ConnectedClients.TryGetValue(rpc.Receive.SenderClientId, out var c) || !c.PlayerObject) return false;
            return CerberusPuzzleUtil.FlatDistance(c.PlayerObject.transform.position, point) <= radius;
        }

        private void OnGUI()
        {
            if (!IsSpawned || Solved || !lever || !CerberusPuzzleUtil.LocalNear(lever.position + (CaseCenter(0) - lever.position) * .5f, hintDistance, 4f)) return;
            var me = CerberusPuzzleUtil.LocalPlayer;
            if (Time.time < failUntil) CerberusPuzzleUtil.Prompt("레버가 덜컥 되돌아갔다… 책장 방향이 맞지 않는다", 1);
            if (me && CerberusPuzzleUtil.FlatDistance(me.position, lever.position) <= leverReach) { CerberusPuzzleUtil.Prompt("[E] 레버 당기기"); return; }
            for (int i = 0; i < cases.Length; i++)
                if (cases[i] && me && CerberusPuzzleUtil.FlatDistance(me.position, CaseCenter(i)) <= caseReach) { CerberusPuzzleUtil.Prompt("[E] 책장 돌리기 (90°)"); return; }
            CerberusPuzzleUtil.Prompt("두 회전 책장을 돌려 숨겨진 뒷면이 보이게 맞춘 뒤 레버를 당기세요");
        }

        [ContextMenu("Test: solve library (host)")]
        private void TestSolve() { if (IsServer && ring) ring.ServerSolve(keyIndex); }
    }
}
