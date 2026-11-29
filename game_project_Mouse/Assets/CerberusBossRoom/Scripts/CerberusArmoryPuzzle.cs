using Unity.Netcode;
using UnityEngine;

namespace CerberusBossRoom
{
    /// <summary>
    /// Armory: carry the heavy stone counterweight (team grab system, left mouse) onto the brass pressure plate.
    /// With two or more players the weight needs two mice to lift; alone it can be lifted by one.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CerberusArmoryPuzzle : NetworkBehaviour
    {
        [SerializeField] private CerberusKeyRing ring;
        [SerializeField] private int keyIndex = 0;
        [SerializeField] private NetworkGrabbable counterweight;
        [SerializeField] private Transform plate;
        [SerializeField, Min(.3f)] private float plateRadius = 1.9f;
        [SerializeField, Min(0f)] private float plateDepress = .1f;
        [SerializeField, Tooltip("Mass when only one player is in the room (one mouse lifts 4).")] private float soloMass = 3f;
        [SerializeField, Tooltip("Mass with 2+ players: needs two mice (4 + 4).")] private float coopMass = 7f;
        [SerializeField, Min(1f)] private float hintDistance = 16f;

        private Rigidbody body;
        private Vector3 startPos, plateBase;
        private Quaternion startRot;
        private float nextMassCheck, pressed;

        private bool Solved => ring && ring.IsSolved(keyIndex);

        private void Awake()
        {
            if (counterweight) { body = counterweight.GetComponent<Rigidbody>(); startPos = counterweight.transform.position; startRot = counterweight.transform.rotation; }
            if (plate) plateBase = plate.position;
        }

        private bool WeightOnPlate()
        {
            if (!body || !plate) return false;
            Vector3 p = body.position;
            return CerberusPuzzleUtil.FlatDistance(p, plateBase) <= plateRadius && p.y > plateBase.y - .5f && p.y < plateBase.y + 3f;
        }

        private void FixedUpdate()
        {
            if (body && Time.time >= nextMassCheck)
            {
                nextMassCheck = Time.time + 1f;
                body.mass = CerberusPuzzleUtil.PlayerCount() >= 2 ? coopMass : soloMass;
            }
            bool on = Solved || WeightOnPlate();
            pressed = Mathf.MoveTowards(pressed, on ? 1f : 0f, Time.fixedDeltaTime * 3f);
            if (plate) plate.position = plateBase + Vector3.down * (plateDepress * pressed);

            if (!IsSpawned || !IsServer || !body) return;
            if (!Solved && !counterweight.HasControlLease && WeightOnPlate() && body.linearVelocity.sqrMagnitude < 1f)
                ring.ServerSolve(keyIndex);
            // fell out of the world: put it back
            if (!body.isKinematic && body.position.y < startPos.y - 8f)
            {
                body.position = startPos; body.rotation = startRot;
                body.linearVelocity = Vector3.zero; body.angularVelocity = Vector3.zero;
            }
        }

        private void OnGUI()
        {
            if (!IsSpawned || Solved || !plate || !CerberusPuzzleUtil.LocalNear(plate.position, hintDistance, 4f)) return;
            bool coop = CerberusPuzzleUtil.PlayerCount() >= 2;
            CerberusPuzzleUtil.Prompt(coop
                ? "무거운 돌 평형추를 둘이 함께 잡아(무기 넣기 Q, 마우스 왼쪽) 황동 압력판 위에 올려놓으세요"
                : "돌 평형추를 잡아(무기 넣기 Q, 마우스 왼쪽) 황동 압력판 위에 올려놓으세요");
        }

        [ContextMenu("Test: solve armory (host)")]
        private void TestSolve() { if (IsServer && ring) ring.ServerSolve(keyIndex); }
    }
}
