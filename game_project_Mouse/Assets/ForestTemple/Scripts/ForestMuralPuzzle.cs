using System;
using Unity.Netcode;
using UnityEngine;

namespace ForestTemple
{
    public sealed class ForestMuralPuzzle : NetworkBehaviour
    {
        [Serializable]
        public struct Piece
        {
            public NetworkGrabbable tile;
            public Transform socket;
            public GameObject installedArt;
        }

        [SerializeField] private Piece[] pieces;
        [SerializeField] private Transform[] doors;
        [SerializeField, Tooltip("On: each door swings around its own pivot (standard gate doors are pivoted at the hinge). Off: pivots are door centres.")]
        private bool doorsPivotAtHinge;
        [SerializeField] private Collider gateBlocker;
        private readonly NetworkVariable<int> placed = new NetworkVariable<int>();
        private Action[] releaseHandlers;
        private Vector3[] closedDoorPositions;
        private Quaternion[] closedDoorRotations;
        private ForestGateSwing[] doorSwings;
        private NetworkGrabbable[] decoys;
        private float doorOpening;
        private Vector3[] startingPositions;
        private Quaternion[] startingRotations;

        private void Awake()
        {
            closedDoorPositions = Array.ConvertAll(doors, door => door.position);
            closedDoorRotations = Array.ConvertAll(doors, door => door.rotation);
            if (doors.Length == 2)
                doorSwings = new[] { new ForestGateSwing(doors[0], doors[1]), new ForestGateSwing(doors[1], doors[0]) };
            decoys = Array.FindAll(transform.parent.GetComponentsInChildren<NetworkGrabbable>(),
                tile => tile.TryGetComponent<ForestTemplePuzzleData>(out var data) && data.role == "decoy");
            startingPositions = Array.ConvertAll(pieces, piece => piece.tile.transform.position);
            startingRotations = Array.ConvertAll(pieces, piece => piece.tile.transform.rotation);
        }

        public override void OnNetworkSpawn()
        {
            placed.OnValueChanged += UpdatePieces;
            if (IsServer)
            {
                releaseHandlers = new Action[pieces.Length];
                for (int i = 0; i < pieces.Length; i++)
                {
                    int index = i;
                    releaseHandlers[i] = () => TryInstall(index);
                    pieces[i].tile.ReleasedOnServer += releaseHandlers[i];
                }
            }
            UpdatePieces(0, placed.Value);
        }

        public override void OnNetworkDespawn()
        {
            placed.OnValueChanged -= UpdatePieces;
            if (releaseHandlers == null) return;
            for (int i = 0; i < pieces.Length; i++)
                pieces[i].tile.ReleasedOnServer -= releaseHandlers[i];
            releaseHandlers = null;
        }

        private Vector3 DropPoint(int index) =>
            pieces[index].socket.position + pieces[index].socket.forward * 1.85f;

        private void TryInstall(int index)
        {
            if ((placed.Value & (1 << index)) != 0) return;
            var delta = pieces[index].tile.GetComponent<Rigidbody>().position - DropPoint(index);
            delta.y = 0;
            if (delta.sqrMagnitude <= 1.55f * 1.55f)
                placed.Value |= 1 << index;
        }

        private void UpdatePieces(int previous, int current)
        {
            for (int i = 0; i < pieces.Length; i++)
            {
                bool installed = (current & (1 << i)) != 0;
                pieces[i].installedArt.SetActive(installed);
                SetTileVisible(pieces[i].tile, !installed);
            }
            foreach (var decoy in decoys)
                SetTileVisible(decoy, !IsComplete());
        }

        private static void SetTileVisible(NetworkGrabbable tile, bool visible)
        {
            foreach (var renderer in tile.GetComponentsInChildren<Renderer>())
                renderer.enabled = visible;
            tile.GetComponent<Collider>().enabled = visible;
            tile.GetComponent<GrabbableObject>().enabled = visible;
            tile.enabled = visible;
            if (!visible) tile.GetComponent<Rigidbody>().isKinematic = true;
        }

        private void FixedUpdate()
        {
            if (!IsSpawned) return;
            doorOpening = Mathf.MoveTowards(doorOpening, IsComplete() ? 1f : 0f, Time.fixedDeltaTime / 1.2f);
            if (doors.Length == 2 && doorsPivotAtHinge)
            {
                float swing = 95f * Mathf.SmoothStep(0f, 1f, doorOpening);
                doorSwings[0].Apply(swing);
                doorSwings[1].Apply(swing);
            }
            else if (doors.Length == 2)
            {
                Vector3 separation = closedDoorPositions[0] - closedDoorPositions[1];
                for (int i = 0; i < doors.Length; i++)
                {
                    float side = i == 0 ? 1f : -1f;
                    Vector3 hinge = closedDoorPositions[i] + separation * (.5f * side);
                    Quaternion swing = Quaternion.AngleAxis(-side * 95f * Mathf.SmoothStep(0f, 1f, doorOpening), Vector3.up);
                    doors[i].SetPositionAndRotation(
                        hinge + swing * (closedDoorPositions[i] - hinge),
                        swing * closedDoorRotations[i]);
                }
            }
            gateBlocker.enabled = doorOpening < 1f;

            if (!IsServer) return;
            for (int i = 0; i < pieces.Length; i++)
            {
                if ((placed.Value & (1 << i)) != 0) continue;
                var body = pieces[i].tile.GetComponent<Rigidbody>();
                if (body.isKinematic || body.position.y >= startingPositions[i].y - 6f) continue;
                body.position = startingPositions[i];
                body.rotation = startingRotations[i];
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
        }

        private void OnGUI()
        {
            if (!IsSpawned || !MouseNetworkSession.LocalPlayer || IsComplete()) return;
            var player = MouseNetworkSession.LocalPlayer.transform;
            if ((player.position - DropPoint(1)).sqrMagnitude > 23f * 23f) return;
            const string message = "후보 10개 중 벽화 조각 6개를 찾아 알맞은 열 앞에 놓으세요";
            GUI.Box(new Rect(Screen.width * .5f - 220f, Screen.height - 112f, 440f, 35f), message);
        }

        private bool IsComplete() => placed.Value == (1 << pieces.Length) - 1;
    }
}
