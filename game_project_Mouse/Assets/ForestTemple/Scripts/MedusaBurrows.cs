using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ForestTemple
{
    public sealed class MedusaBurrows : NetworkBehaviour
    {
        [SerializeField] private MedusaArenaLayout layout;
        [SerializeField] private Transform[] snakes = new Transform[2];
        [SerializeField] private GameObject[] seals = new GameObject[2];
        [SerializeField, Tooltip("Dig/hiss when a snake pops out of or dives back into its burrow (every client).")]
        private AudioClip[] burrowSounds = new AudioClip[0];
        [SerializeField, Range(0f, 1f)] private float burrowVolume = .8f;
        private const float SealRange = 2f;
        private static readonly Vector3 Hidden = Vector3.down * 1000f;
        private readonly NetworkVariable<Vector3> left = new NetworkVariable<Vector3>(Hidden);
        private readonly NetworkVariable<Vector3> right = new NetworkVariable<Vector3>(Hidden);
        private readonly NetworkVariable<int> closed = new NetworkVariable<int>();
        private readonly double[] spawnAt = new double[2];
        private readonly double[] retreatAt = new double[2];
        private MouseHealth boss;
        private MedusaApproach approach;

        public override void OnNetworkSpawn()
        {
            boss = GetComponent<MouseHealth>();
            approach = GetComponent<MedusaApproach>();
            if (!IsServer) return;
            for (int i = 0; i < snakes.Length; i++)
                spawnAt[i] = NetworkManager.ServerTime.Time + 4 + i * 2;
        }

        private void Update()
        {
            if (!IsSpawned || (approach && !approach.EncounterStarted)) return;
            if (IsServer)
            {
                TickSnake(0, left);
                TickSnake(1, right);
            }
            UpdateVisual(0, left.Value);
            UpdateVisual(1, right.Value);
            int near = NearbySeal(MouseNetworkSession.LocalPlayer);
            if (near >= 0 && Keyboard.current != null && Keyboard.current.eKey.wasPressedThisFrame)
                SealRpc(near);
        }

        private bool IsClosed(int index) => (closed.Value & (1 << index)) != 0;

        private int NearbySeal(NetworkObject player)
        {
            if (!player || player.gameObject.scene != gameObject.scene || boss.IsDead ||
                !player.TryGetComponent(out NetworkMousePlayer mouse) || !mouse.IsAlive || mouse.IsPetrified) return -1;
            for (int i = 0; i < layout.SnakeBurrows.Length; i++)
                if (!IsClosed(i) && Vector3.Distance(player.transform.position, layout.SnakeBurrows[i].position) <= SealRange)
                    return i;
            return -1;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void SealRpc(int index, RpcParams rpcParams = default)
        {
            if (index < 0 || !NetworkManager.ConnectedClients.TryGetValue(rpcParams.Receive.SenderClientId, out var sender) ||
                NearbySeal(sender.PlayerObject) != index) return;
            closed.Value |= 1 << index;
        }

        private void TickSnake(int index, NetworkVariable<Vector3> position)
        {
            double now = NetworkManager.ServerTime.Time;
            var exit = layout.SnakeBurrows[index];
            Vector3 mouth = exit.parent.position;
            if (boss.IsDead) { position.Value = Hidden; return; }

            if (position.Value == Hidden)
            {
                if (IsClosed(index) || now < spawnAt[index] || !FindTarget(mouth)) return;
                position.Value = mouth;
                retreatAt[index] = now + 9;
            }

            Vector3 current = position.Value;
            Vector3 outward = exit.position - mouth;
            if (Vector3.Dot(current - mouth, outward.normalized) < outward.magnitude - .05f && now < retreatAt[index])
            {
                position.Value = Vector3.MoveTowards(current, exit.position, Time.deltaTime * 2.6f);
                return;
            }
            var target = now < retreatAt[index] ? FindTarget(current) : null;
            if (!target)
            {
                Vector3 end = IsClosed(index) ? exit.position : mouth;
                if (Vector3.Distance(current, end) < .12f)
                {
                    position.Value = Hidden;
                    spawnAt[index] = now + 5;
                }
                else position.Value = Vector3.MoveTowards(current, end, Time.deltaTime * 3.1f);
                return;
            }

            Vector3 destination = target.transform.position;
            destination.y = mouth.y;
            if (Vector3.Distance(current, destination) < .85f)
            {
                target.GetComponent<MouseHealth>().TakeDamage(1, current);
                retreatAt[index] = now;
                return;
            }
            position.Value = Vector3.MoveTowards(current, destination, Time.deltaTime * 2.8f);
        }

        private NetworkMousePlayer FindTarget(Vector3 origin)
        {
            NetworkMousePlayer best = null;
            float nearest = 20f * 20f;
            foreach (var connection in NetworkManager.ConnectedClientsList)
            {
                var player = connection.PlayerObject;
                if (!player || player.gameObject.scene != gameObject.scene ||
                    (approach && !approach.IsInArena(player.transform.position)) ||
                    !player.TryGetComponent(out NetworkMousePlayer mouse) || !mouse.IsAlive || mouse.IsPetrified) continue;
                float distance = (player.transform.position - origin).sqrMagnitude;
                if (distance >= nearest) continue;
                best = mouse;
                nearest = distance;
            }
            return best;
        }

        private void UpdateVisual(int index, Vector3 position)
        {
            seals[index].SetActive(IsClosed(index));
            var snake = snakes[index];
            if (position == Hidden)
            {
                if (snake.gameObject.activeSelf) PlayBurrow(snake.position);
                snake.gameObject.SetActive(false);
                return;
            }
            if (!snake.gameObject.activeSelf)
            {
                snake.SetPositionAndRotation(position, layout.SnakeBurrows[index].rotation);
                snake.gameObject.SetActive(true);
                PlayBurrow(position);
                return;
            }
            Vector3 delta = position - snake.position;
            if (delta.sqrMagnitude < .000001f) return;
            snake.position = Vector3.MoveTowards(snake.position, position, Time.deltaTime * 6f);
            Quaternion direction = Quaternion.LookRotation(delta);
            snake.rotation = Quaternion.RotateTowards(snake.rotation, direction * Quaternion.Euler(0, Mathf.Sin(Time.time * 19f) * 9f, 0), 420f * Time.deltaTime);
        }

        private void PlayBurrow(Vector3 at)
        {
            if (burrowSounds == null || burrowSounds.Length == 0) return;
            GameSfx.PlayAt(burrowSounds[Random.Range(0, burrowSounds.Length)], at, burrowVolume, Random.Range(.92f, 1.08f), 2f, 28f);
        }

        private readonly ForestZoneHint zoneHint = new ForestZoneHint();

        private void OnGUI()
        {
            zoneHint.Draw(IsSpawned && NearbySeal(MouseNetworkSession.LocalPlayer) >= 0, "[E] 뱀 소환구 막기", .23f);
        }
    }
}
